# Microsoft SQL Server: Go go-mssqldb, database/sql and GORM

From the [Stratum CC Developer Guide: Microsoft SQL Server](https://stratumcc.com/assets/docs/stratum-cc-developer-guide-sql-server.pdf) (chapter 3). Every file in this folder was run against a real Stratum CC cluster through its HA endpoint. Addresses are documentation examples (192.0.2.x); passwords come from the environment.


`github.com/microsoft/go-mssqldb` (the maintained fork) with `database/sql`, and `gorm.io/driver/sqlserver`, which uses the same driver. The `certificate` parameter takes the CA file path and accepts only names ending in `.pem` or `.der`, so copy or link the CA as `erp-sqlserver-ca.pem` (the content stays the same). All files belong to one `main` package.

### 1. Core driver (go-mssqldb)

**`db.go`**

```go
package main

import (
    "database/sql"
    "net/url"
    "os"

    _ "github.com/microsoft/go-mssqldb"
)

const (
    haAddress = "192.0.2.50:1433" // Stratum HA address
    caFile    = "/etc/myapp/certs/erp-sqlserver-ca.pem" // see above
    dbName    = "erp"
    dbUser    = "erp_app"
)

// dsn builds the connection URL; url.Values escapes every value.
func dsn() string {
    query := url.Values{}
    query.Set("database", dbName)
    query.Set("encrypt", "strict")
    query.Set("certificate", caFile)
    query.Set("dial timeout", "5")
    query.Set("app name", "erp-api")
    u := url.URL{
        Scheme:   "sqlserver",
        User:     url.UserPassword(dbUser, os.Getenv("DB_PASSWORD")),
        Host:     haAddress,
        RawQuery: query.Encode(),
    }
    return u.String()
}

func connect() (*sql.DB, error) {
    return sql.Open("sqlserver", dsn())
}
```

**`main.go`**

```go
package main

import (
    "context"
    "database/sql"
    "fmt"
    "log"
    "time"
)

func main() {
    if err := run(); err != nil {
        log.Fatal(err)
    }
}

func run() error {
    db, err := connect()
    if err != nil {
        return err
    }
    defer db.Close()

    ctx, cancel := context.WithTimeout(context.Background(), 10*time.Second)
    defer cancel()

    var name string
    err = db.QueryRowContext(ctx,
        "SELECT name FROM dbo.customers WHERE id = @id",
        sql.Named("id", 42),
    ).Scan(&name)
    if err != nil {
        return fmt.Errorf("query failed: %w", err)
    }
    fmt.Println(name)
    return nil
}
```

### 2. Pool settings and retry (database/sql)

**`retry.go`**

```go
package main

import (
    "context"
    "database/sql"
    "database/sql/driver"
    "errors"
    "io"
    "net"
    "time"

    mssql "github.com/microsoft/go-mssqldb"
)

const maxAttempts = 5

// txWork is the body of one transaction attempt.
type txWork func(*sql.Tx) error

var transientCodes = map[int32]bool{
    233: true, 596: true, 976: true, 978: true, 983: true, 1205: true,
    3906: true, 4060: true, 10053: true, 10054: true,
}

// configurePool renews connections so none stays pinned to an old node.
func configurePool(db *sql.DB) {
    db.SetMaxOpenConns(20)
    db.SetMaxIdleConns(10)
    db.SetConnMaxLifetime(10 * time.Minute)
    db.SetConnMaxIdleTime(2 * time.Minute)
}

func isTransient(err error) bool {
    var sqlErr mssql.Error
    if errors.As(err, &sqlErr) {
        return transientCodes[sqlErr.Number]
    }
    var netErr net.Error
    return errors.As(err, &netErr) ||
        errors.Is(err, driver.ErrBadConn) ||
        errors.Is(err, io.EOF)
}

func withRetry(ctx context.Context, db *sql.DB, work txWork) error {
    delay := 500 * time.Millisecond
    for attempt := 1; ; attempt++ {
        err := runTx(ctx, db, work)
        if err == nil || !isTransient(err) || attempt >= maxAttempts {
            return err
        }
        select {
        case <-time.After(delay):
        case <-ctx.Done():
            return ctx.Err()
        }
        delay = min(delay*2, 8*time.Second)
    }
}

func runTx(ctx context.Context, db *sql.DB, work txWork) error {
    tx, err := db.BeginTx(ctx, nil)
    if err != nil {
        return err
    }
    defer tx.Rollback() // does nothing after a successful Commit
    if err := work(tx); err != nil {
        return err
    }
    return tx.Commit()
}

func addOrder(
    ctx context.Context, db *sql.DB, key string, total float64,
) error {
    return withRetry(ctx, db, func(tx *sql.Tx) error {
        _, err := tx.ExecContext(ctx,
            `IF NOT EXISTS (SELECT 1 FROM dbo.orders WHERE order_key = @key)
             INSERT INTO dbo.orders (order_key, total) VALUES (@key, @total)`,
            sql.Named("key", key), sql.Named("total", total))
        return err
    })
}
```

### 3. Framework: GORM with Gin (gorm.io/driver/sqlserver)

**`main.go`**

```go
package main

import (
    "errors"
    "log"
    "net/http"

    "github.com/gin-gonic/gin"
    "gorm.io/driver/sqlserver"
    "gorm.io/gorm"
)

type Customer struct {
    ID   int
    Name string
}

func main() {
    gdb, err := gorm.Open(sqlserver.Open(dsn()), &gorm.Config{})
    if err != nil {
        log.Fatal(err)
    }
    sqlDB, err := gdb.DB()
    if err != nil {
        log.Fatal(err)
    }
    configurePool(sqlDB)

    router := gin.Default()
    router.GET("/customers/:id", func(c *gin.Context) {
        var customer Customer
        id := c.Param("id")
        err := gdb.WithContext(c).First(&customer, "id = ?", id).Error
        switch {
        case errors.Is(err, gorm.ErrRecordNotFound):
            c.JSON(http.StatusNotFound, gin.H{"error": "not found"})
        case err != nil:
            c.AbortWithError(http.StatusInternalServerError, err)
        default:
            c.JSON(http.StatusOK, customer)
        }
    })
    log.Fatal(router.Run(":8080"))
}
```

This `main.go` replaces the one from tier 1 and reuses `dsn()` and `configurePool()`. For writes, call `gdb.Transaction(...)` inside a loop like `withRetry` so a transaction cut by a failover runs again.

> [!NOTE]
> **Other ways to connect**
>
> Connecting to a node directly is supported, but it is not the default in this guide. Consider it only when the cluster has no HA endpoint: connect to the current primary's own address (`192.0.2.11:1433`) with the same settings, then change the address after every switchover or failover. Reports can read from a secondary's own address with `ApplicationIntent=ReadOnly`.

---

[All languages for Microsoft SQL Server](../README.md) · [All databases](../../README.md) · Never lose the data: it is the main principle of Stratum CC.
