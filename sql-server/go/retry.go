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
