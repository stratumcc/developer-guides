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
