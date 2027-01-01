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
