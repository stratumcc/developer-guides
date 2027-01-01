# Percona XtraDB Cluster and MariaDB Galera: Go go-sql-driver/mysql, database/sql and GORM

From the [Stratum CC Developer Guide: Percona XtraDB Cluster and MariaDB Galera](https://stratumcc.com/assets/docs/stratum-cc-developer-guide-mysql-mariadb.pdf) (chapter 3). Every file in this folder was run against a real Stratum CC cluster through its HA endpoint. Addresses are documentation examples (192.0.2.x); passwords come from the environment.


go-sql-driver/mysql 1.8 or later with Go 1.21 or later. The driver has no CA-only mode, so the example registers a `tls.Config` that verifies the chain in `VerifyConnection` and skips only the host name check. The three files belong to one package.

### 1. Core driver (github.com/go-sql-driver/mysql)

**`main.go`**

```go
package main

import (
    "crypto/tls"
    "crypto/x509"
    "database/sql"
    "errors"
    "fmt"
    "log"
    "os"
    "time"

    "github.com/go-sql-driver/mysql"
)

const (
    haAddr = "192.0.2.50:3306"
    dbName = "orders"
    dbUser = "orders_app"
    caFile = "/etc/myapp/certs/orders-galera-ca.crt"
)

// registerTLS checks the chain against the cluster CA but not the host
// name: the node certificates do not name the HA address.
func registerTLS() error {
    pem, err := os.ReadFile(caFile)
    if err != nil {
        return err
    }
    roots := x509.NewCertPool()
    if !roots.AppendCertsFromPEM(pem) {
        return errors.New("no CA certificate in " + caFile)
    }
    return mysql.RegisterTLSConfig("stratum", &tls.Config{
        MinVersion:         tls.VersionTLS12,
        InsecureSkipVerify: true, // replaced by VerifyConnection below
        VerifyConnection: func(cs tls.ConnectionState) error {
            if len(cs.PeerCertificates) == 0 {
                return errors.New("server sent no certificate")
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
    })
}

func connect() (*sql.DB, error) {
    if err := registerTLS(); err != nil {
        return nil, err
    }
    cfg := mysql.NewConfig()
    cfg.Net = "tcp"
    cfg.Addr = haAddr
    cfg.DBName = dbName
    cfg.User = dbUser
    cfg.Passwd = os.Getenv("DB_PASSWORD")
    cfg.TLSConfig = "stratum"
    cfg.Timeout = 5 * time.Second
    cfg.ReadTimeout = 30 * time.Second
    cfg.WriteTimeout = 30 * time.Second
    cfg.ParseTime = true
    return sql.Open("mysql", cfg.FormatDSN())
}

func main() {
    db, err := connect()
    if err != nil {
        log.Fatal(err)
    }
    defer db.Close()

    var node string
    if err := db.QueryRow("SELECT @@hostname").Scan(&node); err != nil {
        log.Fatalf("query failed: %v", err)
    }
    fmt.Println("Connected to", node)
}
```

Go code is shown with 4 spaces for print; `gofmt` turns them into tabs.

### 2. Pool settings and retry (database/sql)

**`retry.go`**

```go
package main

import (
    "context"
    "database/sql"
    "database/sql/driver"
    "errors"
    "time"

    "github.com/go-sql-driver/mysql"
)

const (
    maxAttempts = 5
    maxDelay    = 8 * time.Second
)

var transientCodes = map[uint16]bool{
    1213: true, 1205: true, 1047: true, 1290: true, 2006: true, 2013: true,
}

// configurePool keeps connections short-lived, so none stays on an old
// writer after a failover.
func configurePool(db *sql.DB) {
    db.SetMaxOpenConns(20)
    db.SetMaxIdleConns(10)
    db.SetConnMaxLifetime(10 * time.Minute)
    db.SetConnMaxIdleTime(time.Minute)
}

func isTransient(err error) bool {
    var me *mysql.MySQLError
    if errors.As(err, &me) {
        return transientCodes[me.Number]
    }
    return errors.Is(err, driver.ErrBadConn) ||
        errors.Is(err, mysql.ErrInvalidConn)
}

type txFunc func(*sql.Tx) error

// withRetry runs work in one transaction, again on a transient error.
func withRetry(ctx context.Context, db *sql.DB, work txFunc) error {
    delay := 500 * time.Millisecond
    for attempt := 1; ; attempt++ {
        err := runTx(ctx, db, work)
        if err == nil || attempt == maxAttempts || !isTransient(err) {
            return err
        }
        select {
        case <-time.After(delay):
        case <-ctx.Done():
            return ctx.Err()
        }
        delay = min(delay*2, maxDelay)
    }
}

func runTx(ctx context.Context, db *sql.DB, work txFunc) error {
    tx, err := db.BeginTx(ctx, nil)
    if err != nil {
        return err
    }
    defer tx.Rollback() // no effect after a successful Commit
    if err := work(tx); err != nil {
        return err
    }
    return tx.Commit()
}
```

### 3. Framework: GORM with Gin (gorm.io/driver/mysql)

**`api.go`**

```go
package main

import (
    "database/sql"
    "errors"
    "net/http"

    "github.com/gin-gonic/gin"
    gormmysql "gorm.io/driver/mysql"
    "gorm.io/gorm"
)

type Order struct {
    ID        uint64 `json:"id"`
    RequestID string `json:"requestId"`
    Item      string `json:"item"`
}

// serveAPI reuses the pool from connect(), so GORM keeps the same TLS
// settings. main calls it in place of the test query.
func serveAPI(db *sql.DB) error {
    gdb, err := gorm.Open(gormmysql.New(gormmysql.Config{Conn: db}),
        &gorm.Config{})
    if err != nil {
        return err
    }

    r := gin.Default()
    r.GET("/orders/:id", func(c *gin.Context) {
        var order Order
        err := gdb.WithContext(c).First(&order, "id = ?", c.Param("id")).Error
        switch {
        case errors.Is(err, gorm.ErrRecordNotFound):
            c.JSON(http.StatusNotFound, gin.H{"error": "not found"})
        case err != nil:
            c.Error(err)
            c.JSON(http.StatusInternalServerError, gin.H{"error": "database"})
        default:
            c.JSON(http.StatusOK, order)
        }
    })
    return r.Run(":8080")
}
```

> [!NOTE]
> **Other ways to connect**
>
> Connecting to one node address works and is supported: set `RootCAs: roots, ServerName: "192.0.2.11"` in the `tls.Config` and drop `InsecureSkipVerify` and `VerifyConnection` for full verification. The driver does not move to another node by itself, so it is not the default in this guide; consider it only when the cluster has no HA endpoint.

---

[All languages for Percona XtraDB Cluster and MariaDB Galera](../README.md) · [All databases](../../README.md) · Never lose the data: it is the main principle of Stratum CC.
