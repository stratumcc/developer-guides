# MongoDB and Percona Server for MongoDB: Go mongo-go-driver v2 and Gin

From the [Stratum CC Developer Guide: MongoDB and Percona Server for MongoDB](https://stratumcc.com/assets/docs/stratum-cc-developer-guide-mongodb.pdf) (chapter 3). Every file in this folder was run against a real Stratum CC cluster through its HA endpoint. Addresses are documentation examples (192.0.2.x); passwords come from the environment.


Use `go.mongodb.org/mongo-driver/v2`. In v2, `mongo.Connect` takes only options (no context). The URI has no `tlsAllowInvalidHostnames` option, so `haTLS` builds a `tls.Config` that checks the chain against the CA and skips only the name (the `VerifyConnection` pattern of the `crypto/tls` documentation). The three files below belong to one `main` package.

### 1. Core driver (go.mongodb.org/mongo-driver/v2/mongo)

**`main.go`**

```go
package main

import (
    "context"
    "crypto/tls"
    "crypto/x509"
    "errors"
    "fmt"
    "log"
    "os"
    "time"

    "go.mongodb.org/mongo-driver/v2/bson"
    "go.mongodb.org/mongo-driver/v2/mongo"
    "go.mongodb.org/mongo-driver/v2/mongo/options"
)

const (
    caFile   = "/etc/myapp/certs/catalog-mongo-ca.crt"
    mongoURI = "mongodb://192.0.2.50:27017/" + // HA endpoint
        "?directConnection=true&w=majority&retryWrites=true"
)

// haTLS checks the node certificate against the cluster CA but not its
// name: node certificates do not name the HA address.
func haTLS() (*tls.Config, error) {
    pem, err := os.ReadFile(caFile)
    if err != nil {
        return nil, err
    }
    roots := x509.NewCertPool()
    if !roots.AppendCertsFromPEM(pem) {
        return nil, errors.New("no certificate in " + caFile)
    }
    return &tls.Config{
        InsecureSkipVerify: true, // VerifyConnection checks the chain
        VerifyConnection: func(cs tls.ConnectionState) error {
            opts := x509.VerifyOptions{
                Roots:         roots,
                Intermediates: x509.NewCertPool(),
            }
            for _, cert := range cs.PeerCertificates[1:] {
                opts.Intermediates.AddCert(cert)
            }
            _, err := cs.PeerCertificates[0].Verify(opts)
            return err
        },
    }, nil
}

func clientOptions() (*options.ClientOptions, error) {
    tlsConfig, err := haTLS()
    if err != nil {
        return nil, err
    }
    return options.Client().
        ApplyURI(mongoURI).
        SetTLSConfig(tlsConfig).
        SetAuth(options.Credential{
            Username:   "catalog_app",
            Password:   os.Getenv("DB_PASSWORD"),
            AuthSource: "admin",
        }).
        SetConnectTimeout(5 * time.Second).
        SetServerSelectionTimeout(15 * time.Second), nil
}

func main() {
    if err := run(); err != nil {
        log.Fatal(err)
    }
}

func run() error {
    opts, err := clientOptions()
    if err != nil {
        return err
    }
    client, err := mongo.Connect(opts)
    if err != nil {
        return err
    }
    defer client.Disconnect(context.Background())

    ctx, cancel := context.WithTimeout(context.Background(), 20*time.Second)
    defer cancel()

    var product bson.M
    err = client.Database("catalog").Collection("products").
        FindOne(ctx, bson.D{{Key: "sku", Value: "A-100"}}).
        Decode(&product)
    if err != nil {
        return err
    }
    fmt.Println(product)
    return nil
}
```

### 2. Pool settings and retry helper (options, mongo.ServerError)

**`orders.go`**

```go
package main

import (
    "context"
    "errors"
    "time"

    "go.mongodb.org/mongo-driver/v2/bson"
    "go.mongodb.org/mongo-driver/v2/mongo"
    "go.mongodb.org/mongo-driver/v2/mongo/options"
)

const maxAttempts = 5

var transientCodes = []int{10107, 189, 11602}

// newPooledClient is called once at start-up; the client is the pool.
func newPooledClient() (*mongo.Client, error) {
    opts, err := clientOptions()
    if err != nil {
        return nil, err
    }
    return mongo.Connect(opts.
        SetMaxPoolSize(50).
        SetMinPoolSize(5).
        SetMaxConnIdleTime(10 * time.Minute))
}

// retryable matches the driver's "connection pool was cleared" error,
// which follows a lost connection and is not a network error itself.
type retryable interface{ Retryable() bool }

func isTransient(err error) bool {
    if mongo.IsNetworkError(err) {
        return true
    }
    var re retryable
    if errors.As(err, &re) && re.Retryable() {
        return true
    }
    var se mongo.ServerError
    if !errors.As(err, &se) {
        return false
    }
    for _, code := range transientCodes {
        if se.HasErrorCode(code) {
            return true
        }
    }
    return false
}

// The driver retries a write once; an election can last longer than that.
func withRetry(ctx context.Context, op func(context.Context) error) error {
    delay := 500 * time.Millisecond
    for attempt := 1; ; attempt++ {
        err := op(ctx)
        if err == nil || attempt == maxAttempts || !isTransient(err) {
            return err
        }
        select {
        case <-ctx.Done():
            return ctx.Err()
        case <-time.After(delay):
        }
        delay = min(delay*2, 8*time.Second)
    }
}

// The caller makes orderKey, so a repeat finds the existing order.
func placeOrder(ctx context.Context, orders *mongo.Collection,
    orderKey, sku string) error {
    filter := bson.D{{Key: "_id", Value: orderKey}}
    update := bson.D{{Key: "$setOnInsert", Value: bson.D{
        {Key: "sku", Value: sku},
        {Key: "qty", Value: 1},
    }}}
    opts := options.UpdateOne().SetUpsert(true)
    return withRetry(ctx, func(ctx context.Context) error {
        _, err := orders.UpdateOne(ctx, filter, update, opts)
        return err
    })
}
```

For a multi-document change use `sess.WithTransaction(ctx, func(ctx context.Context) (any, error) { ... })`, which retries by itself.

### 3. Framework: Gin (gin-gonic/gin (GORM does not support MongoDB))

**`http.go`**

```go
package main

import (
    "errors"
    "log"
    "net/http"

    "github.com/gin-gonic/gin"
    "go.mongodb.org/mongo-driver/v2/bson"
    "go.mongodb.org/mongo-driver/v2/mongo"
)

// routes gets the shared client from newPooledClient.
func routes(client *mongo.Client) *gin.Engine {
    products := client.Database("catalog").Collection("products")

    r := gin.Default()
    r.GET("/products/:sku", func(c *gin.Context) {
        var product bson.M
        filter := bson.D{{Key: "sku", Value: c.Param("sku")}}
        err := products.FindOne(c.Request.Context(), filter).Decode(&product)
        switch {
        case errors.Is(err, mongo.ErrNoDocuments):
            c.Status(http.StatusNotFound)
        case err != nil:
            log.Printf("find product: %v", err)
            c.Status(http.StatusServiceUnavailable)
        default:
            c.JSON(http.StatusOK, product)
        }
    })
    return r
}
```

In the web service, `main` calls `newPooledClient()` once and then `routes(client).Run(":8080")`.

> [!NOTE]
> **Other ways to connect**
>
> Without an HA endpoint, use the member list with `tls=true&tlsCAFile=...` in the URI and no custom `tls.Config`: `mongodb://192.0.2.11:27017,192.0.2.12:27017,192.0.2.13:27017/?replicaSet=catalog-mongo`. The driver then finds the primary, follows elections and checks host names itself. This works and Stratum's console names it a good choice for drivers that support it; this guide uses the HA endpoint as its one default.

---

[All languages for MongoDB and Percona Server for MongoDB](../README.md) · [All databases](../../README.md) · Never lose the data: it is the main principle of Stratum CC.
