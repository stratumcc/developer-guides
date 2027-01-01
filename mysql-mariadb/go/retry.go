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
