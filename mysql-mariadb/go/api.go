package main

import (
    "database/sql"
    "errors"
    "net/http"

    "github.com/gin-gonic/gin"
    gormmysql "gorm.io/driver/mysql"
    "gorm.io/gorm"
)

type Order struct {
    ID        uint64 `json:"id"`
    RequestID string `json:"requestId"`
    Item      string `json:"item"`
}

// serveAPI reuses the pool from connect(), so GORM keeps the same TLS
// settings. main calls it in place of the test query.
func serveAPI(db *sql.DB) error {
    gdb, err := gorm.Open(gormmysql.New(gormmysql.Config{Conn: db}),
        &gorm.Config{})
    if err != nil {
        return err
    }

    r := gin.Default()
    r.GET("/orders/:id", func(c *gin.Context) {
        var order Order
        err := gdb.WithContext(c).First(&order, "id = ?", c.Param("id")).Error
        switch {
        case errors.Is(err, gorm.ErrRecordNotFound):
            c.JSON(http.StatusNotFound, gin.H{"error": "not found"})
        case err != nil:
            c.Error(err)
            c.JSON(http.StatusInternalServerError, gin.H{"error": "database"})
        default:
            c.JSON(http.StatusOK, order)
        }
    })
    return r.Run(":8080")
}
