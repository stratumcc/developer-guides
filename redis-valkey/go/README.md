# Redis and Valkey: Go go-redis v9 and Gin

From the [Stratum CC Developer Guide: Redis and Valkey](https://stratumcc.com/assets/docs/stratum-cc-developer-guide-redis-valkey.pdf) (chapter 3). Every file in this folder was run against a real Stratum CC cluster through its HA endpoint. Addresses are documentation examples (192.0.2.x); passwords come from the environment.


Use github.com/redis/go-redis/v9. It retries network errors and `READONLY` or `LOADING` replies up to `MaxRetries` times (default 3) within one call, on a new connection each time.

### 1. Core driver (github.com/redis/go-redis/v9)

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

    "github.com/redis/go-redis/v9"
)

const (
    addr   = "192.0.2.50:6379" // HA endpoint: always the current master
    caFile = "/etc/myapp/certs/session-cache-ca.crt"
)

// tlsConfig checks the certificate chain against the cluster CA. Node
// certificates do not name the HA address, so the name is not checked.
func tlsConfig() (*tls.Config, error) {
    pem, err := os.ReadFile(caFile)
    if err != nil {
        return nil, err
    }
    roots := x509.NewCertPool()
    if !roots.AppendCertsFromPEM(pem) {
        return nil, fmt.Errorf("no certificate found in %s", caFile)
    }
    return &tls.Config{
        MinVersion:         tls.VersionTLS12,
        InsecureSkipVerify: true, // replaced by VerifyConnection below
        VerifyConnection: func(cs tls.ConnectionState) error {
            if len(cs.PeerCertificates) == 0 {
                return errors.New("no server certificate")
            }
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

func connect() (*redis.Client, error) {
    tlsCfg, err := tlsConfig()
    if err != nil {
        return nil, err
    }
    return redis.NewClient(&redis.Options{
        Addr:        addr,
        Password:    os.Getenv("REDIS_PASSWORD"),
        TLSConfig:   tlsCfg,
        DialTimeout: 3 * time.Second,
        ReadTimeout: 3 * time.Second,
    }), nil
}

func run() error {
    rdb, err := connect()
    if err != nil {
        return err
    }
    defer rdb.Close()

    ctx := context.Background()
    if err := rdb.Set(ctx, "greeting", "hello", 0).Err(); err != nil {
        return err
    }
    greeting, err := rdb.Get(ctx, "greeting").Result()
    if err != nil {
        return err
    }
    fmt.Println(greeting)
    return nil
}

func main() {
    if err := run(); err != nil {
        log.Fatal(err)
    }
}
```

### 2. Retries and pool settings (retry.go)

The helper covers a failover that lasts longer than the client's own retries. Pool fields (`PoolSize`, `MinIdleConns`, `ConnMaxIdleTime`) go into `redis.Options`.

**`retry.go`**

```go
package main

import (
    "context"
    "errors"
    "io"
    "log"
    "net"
    "strings"
    "time"

    "github.com/redis/go-redis/v9"
)

const maxAttempts = 5

var transientReplies = []string{"READONLY", "LOADING", "MASTERDOWN"}

func isTransient(err error) bool {
    var netErr net.Error
    if errors.Is(err, io.EOF) || errors.As(err, &netErr) {
        return true
    }
    var reply redis.Error
    if !errors.As(err, &reply) {
        return false
    }
    for _, code := range transientReplies {
        if strings.HasPrefix(reply.Error(), code) {
            return true
        }
    }
    return false
}

func withRetry(ctx context.Context, command func() error) error {
    delay := 500 * time.Millisecond
    for attempt := 1; ; attempt++ {
        err := command()
        if err == nil || !isTransient(err) || attempt >= maxAttempts {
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

// recordOnce reports true the first time a request ID is seen.
func recordOnce(
    ctx context.Context, rdb *redis.Client, id string,
) (bool, error) {
    var first bool
    err := withRetry(ctx, func() error {
        var err error
        first, err = rdb.SetNX(ctx, "req:"+id, "done", 24*time.Hour).Result()
        return err
    })
    if err != nil {
        return false, err
    }
    // Replication is asynchronous: wait up to 1 s for one replica.
    if n, err := rdb.Wait(ctx, 1, time.Second).Result(); err == nil && n < 1 {
        log.Printf("req:%s is not on a replica yet", id)
    }
    return first, nil
}
```

### 3. Framework: Gin (github.com/gin-gonic/gin)

The web service's `main.go` replaces the one of tier 1 and keeps `connect()`.

**`main.go`**

```go
package main

import (
    "context"
    "log"
    "net/http"
    "time"

    "github.com/gin-gonic/gin"
)

func main() {
    rdb, err := connect() // one client for the whole process
    if err != nil {
        log.Fatal(err)
    }

    router := gin.Default()
    router.GET("/visits", func(c *gin.Context) {
        ctx, cancel := context.WithTimeout(c.Request.Context(), 2*time.Second)
        defer cancel()
        visits, err := rdb.Incr(ctx, "visits").Result()
        if err != nil {
            log.Printf("incr visits: %v", err)
            c.JSON(http.StatusServiceUnavailable,
                gin.H{"error": "cache unavailable"})
            return
        }
        c.JSON(http.StatusOK, gin.H{"visits": visits})
    })
    log.Fatal(router.Run(":8080"))
}
```

> [!NOTE]
> **Other ways to connect**
>
> Without an HA endpoint, `redis.NewFailoverClient` with `MasterName: "stratum"`, the three Sentinel addresses (port 26379), `SentinelPassword` and `TLSConfig: &tls.Config{RootCAs: roots}` asks the Sentinels for the master, with the host name check on.

---

[All languages for Redis and Valkey](../README.md) · [All databases](../../README.md) · Never lose the data: it is the main principle of Stratum CC.
