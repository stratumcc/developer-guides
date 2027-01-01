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
