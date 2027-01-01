# PostgreSQL: Go pgx v5, pgxpool, GORM and Gin

From the [Stratum CC Developer Guide: PostgreSQL](https://stratumcc.com/assets/docs/stratum-cc-developer-guide-postgresql.pdf) (chapter 3). Every file in this folder was run against a real Stratum CC cluster through its HA endpoint. Addresses are documentation examples (192.0.2.x); passwords come from the environment.


Use `github.com/jackc/pgx/v5` and Go 1.21 or later. pgx reads libpq-style connection strings, including `sslmode` and `sslrootcert`, without needing libpq itself. The three files below belong to one package.

### 1. Core driver (pgx)

**`main.go`**

```go
package main

import (
    "context"
    "fmt"
    "log"
    "os"
    "time"

    "github.com/jackc/pgx/v5"
)

const caFile = "/etc/myapp/certs/billing-pg-ca.crt"

// HA endpoint: verify-ca checks the chain, not the host name.
const dsn = "host=192.0.2.50 port=5432 dbname=billing user=billing_app " +
    "sslmode=verify-ca sslrootcert=" + caFile + " connect_timeout=5"

func connect(ctx context.Context) (*pgx.Conn, error) {
    cfg, err := pgx.ParseConfig(dsn)
    if err != nil {
        return nil, err
    }
    cfg.Password = os.Getenv("DB_PASSWORD")
    return pgx.ConnectConfig(ctx, cfg)
}

func main() {
    if err := run(); err != nil {
        log.Fatal(err)
    }
}

func run() error {
    ctx, cancel := context.WithTimeout(context.Background(), 20*time.Second)
    defer cancel()

    conn, err := connect(ctx)
    if err != nil {
        return fmt.Errorf("connect: %w", err)
    }
    defer conn.Close(ctx)

    var node string
    var standby bool
    err = conn.QueryRow(ctx,
        "SELECT host(inet_server_addr()), pg_is_in_recovery()",
    ).Scan(&node, &standby)
    if err != nil {
        return fmt.Errorf("query: %w", err)
    }
    fmt.Printf("Connected to %s (standby: %t)\n", node, standby)
    return nil
}
```

### 2. Pool settings and retry helper (pgxpool)

**`db.go`**

```go
package main

import (
    "context"
    "errors"
    "io"
    "net"
    "os"
    "strings"
    "time"

    "github.com/jackc/pgx/v5"
    "github.com/jackc/pgx/v5/pgconn"
    "github.com/jackc/pgx/v5/pgxpool"
)

const maxAttempts = 5

var transientCodes = map[string]bool{
    "57P01": true, "57P02": true, "57P03": true,
    "25006": true, "40001": true, "40P01": true,
}

func newPool(ctx context.Context) (*pgxpool.Pool, error) {
    cfg, err := pgxpool.ParseConfig(dsn)
    if err != nil {
        return nil, err
    }
    cfg.ConnConfig.Password = os.Getenv("DB_PASSWORD")
    cfg.MaxConns = 20
    cfg.MaxConnLifetime = 5 * time.Minute
    cfg.HealthCheckPeriod = 30 * time.Second
    return pgxpool.NewWithConfig(ctx, cfg)
}

func isTransient(err error) bool {
    var pgErr *pgconn.PgError
    if errors.As(err, &pgErr) {
        return strings.HasPrefix(pgErr.Code, "08") || transientCodes[pgErr.Code]
    }
    // No server reply: the connection failed or was cut.
    var connErr *pgconn.ConnectError
    var netErr net.Error
    return errors.As(err, &connErr) || errors.As(err, &netErr) ||
        errors.Is(err, io.ErrUnexpectedEOF) || pgconn.SafeToRetry(err)
}

func withRetry(
    ctx context.Context, pool *pgxpool.Pool, work func(pgx.Tx) error,
) error {
    delay := 500 * time.Millisecond
    for attempt := 1; ; attempt++ {
        err := pgx.BeginFunc(ctx, pool, work)
        if err == nil || !isTransient(err) || attempt == maxAttempts {
            return err
        }
        var pgErr *pgconn.PgError
        if errors.As(err, &pgErr) && pgErr.Code == "25006" {
            pool.Reset() // drop connections that point at the old primary
        }
        select {
        case <-time.After(delay):
        case <-ctx.Done():
            return ctx.Err()
        }
        delay = min(delay*2, 8*time.Second)
    }
}
```

### 3. Framework: GORM with Gin (gorm.io/driver/postgres)

**`api.go`**

```go
package main

import (
    "net/http"
    "os"
    "time"

    "github.com/gin-gonic/gin"
    "github.com/jackc/pgx/v5"
    "github.com/jackc/pgx/v5/stdlib"
    "gorm.io/driver/postgres"
    "gorm.io/gorm"
    "gorm.io/gorm/clause"
)

type Payment struct {
    ID             uint   `gorm:"primaryKey"`
    IdempotencyKey string `gorm:"uniqueIndex" json:"key"`
    Amount         int64  `json:"amount"`
}

func openGorm() (*gorm.DB, error) {
    cfg, err := pgx.ParseConfig(dsn)
    if err != nil {
        return nil, err
    }
    cfg.Password = os.Getenv("DB_PASSWORD")
    sqlDB := stdlib.OpenDB(*cfg)
    sqlDB.SetMaxOpenConns(20)
    sqlDB.SetConnMaxLifetime(5 * time.Minute)
    return gorm.Open(postgres.New(postgres.Config{Conn: sqlDB}), &gorm.Config{})
}

func newRouter(db *gorm.DB) *gin.Engine {
    r := gin.Default()
    r.POST("/payments", func(c *gin.Context) {
        var p Payment
        if err := c.ShouldBindJSON(&p); err != nil {
            c.AbortWithError(http.StatusBadRequest, err)
            return
        }
        // A repeated idempotency key inserts nothing.
        err := db.Clauses(clause.OnConflict{DoNothing: true}).Create(&p).Error
        if err != nil {
            c.AbortWithError(http.StatusServiceUnavailable, err)
            return
        }
        c.Status(http.StatusCreated)
    })
    return r
}
```

Start it from `main` with `newRouter(db).Run(":8080")`. GORM returns the pgx error unchanged, so `isTransient` from `db.go` decides whether to run the insert again.

> [!NOTE]
> **Other ways to connect**
>
> Without an HA endpoint, pgx tries comma-separated hosts in order and keeps the primary: `host=192.0.2.11,192.0.2.12,192.0.2.13 target_session_attrs=read-write sslmode=verify-full`.

---

[All languages for PostgreSQL](../README.md) · [All databases](../../README.md) · Never lose the data: it is the main principle of Stratum CC.
