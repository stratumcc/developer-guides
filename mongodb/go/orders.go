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
