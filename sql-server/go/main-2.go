package main

import (
    "errors"
    "log"
    "net/http"

    "github.com/gin-gonic/gin"
    "gorm.io/driver/sqlserver"
    "gorm.io/gorm"
)

type Customer struct {
    ID   int
    Name string
}

func main() {
    gdb, err := gorm.Open(sqlserver.Open(dsn()), &gorm.Config{})
    if err != nil {
        log.Fatal(err)
    }
    sqlDB, err := gdb.DB()
    if err != nil {
        log.Fatal(err)
    }
    configurePool(sqlDB)

    router := gin.Default()
    router.GET("/customers/:id", func(c *gin.Context) {
        var customer Customer
        id := c.Param("id")
        err := gdb.WithContext(c).First(&customer, "id = ?", id).Error
        switch {
        case errors.Is(err, gorm.ErrRecordNotFound):
            c.JSON(http.StatusNotFound, gin.H{"error": "not found"})
        case err != nil:
            c.AbortWithError(http.StatusInternalServerError, err)
        default:
            c.JSON(http.StatusOK, customer)
        }
    })
    log.Fatal(router.Run(":8080"))
}
