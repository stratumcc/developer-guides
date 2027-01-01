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
