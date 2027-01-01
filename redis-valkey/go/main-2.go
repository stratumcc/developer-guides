package main

import (
    "context"
    "log"
    "net/http"
    "time"

    "github.com/gin-gonic/gin"
)

func main() {
    rdb, err := connect() // one client for the whole process
    if err != nil {
        log.Fatal(err)
    }

    router := gin.Default()
    router.GET("/visits", func(c *gin.Context) {
        ctx, cancel := context.WithTimeout(c.Request.Context(), 2*time.Second)
        defer cancel()
        visits, err := rdb.Incr(ctx, "visits").Result()
        if err != nil {
            log.Printf("incr visits: %v", err)
            c.JSON(http.StatusServiceUnavailable,
                gin.H{"error": "cache unavailable"})
            return
        }
        c.JSON(http.StatusOK, gin.H{"visits": visits})
    })
    log.Fatal(router.Run(":8080"))
}
