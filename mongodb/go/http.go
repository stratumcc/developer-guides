package main

import (
    "errors"
    "log"
    "net/http"

    "github.com/gin-gonic/gin"
    "go.mongodb.org/mongo-driver/v2/bson"
    "go.mongodb.org/mongo-driver/v2/mongo"
)

// routes gets the shared client from newPooledClient.
func routes(client *mongo.Client) *gin.Engine {
    products := client.Database("catalog").Collection("products")

    r := gin.Default()
    r.GET("/products/:sku", func(c *gin.Context) {
        var product bson.M
        filter := bson.D{{Key: "sku", Value: c.Param("sku")}}
        err := products.FindOne(c.Request.Context(), filter).Decode(&product)
        switch {
        case errors.Is(err, mongo.ErrNoDocuments):
            c.Status(http.StatusNotFound)
        case err != nil:
            log.Printf("find product: %v", err)
            c.Status(http.StatusServiceUnavailable)
        default:
            c.JSON(http.StatusOK, product)
        }
    })
    return r
}
