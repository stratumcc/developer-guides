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
