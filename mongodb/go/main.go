package main

import (
    "context"
    "crypto/tls"
    "crypto/x509"
    "errors"
    "fmt"
    "log"
    "os"
    "time"

    "go.mongodb.org/mongo-driver/v2/bson"
    "go.mongodb.org/mongo-driver/v2/mongo"
    "go.mongodb.org/mongo-driver/v2/mongo/options"
)

const (
    caFile   = "/etc/myapp/certs/catalog-mongo-ca.crt"
    mongoURI = "mongodb://192.0.2.50:27017/" + // HA endpoint
        "?directConnection=true&w=majority&retryWrites=true"
)

// haTLS checks the node certificate against the cluster CA but not its
// name: node certificates do not name the HA address.
func haTLS() (*tls.Config, error) {
    pem, err := os.ReadFile(caFile)
    if err != nil {
        return nil, err
    }
    roots := x509.NewCertPool()
    if !roots.AppendCertsFromPEM(pem) {
        return nil, errors.New("no certificate in " + caFile)
    }
    return &tls.Config{
        InsecureSkipVerify: true, // VerifyConnection checks the chain
        VerifyConnection: func(cs tls.ConnectionState) error {
            opts := x509.VerifyOptions{
                Roots:         roots,
                Intermediates: x509.NewCertPool(),
            }
            for _, cert := range cs.PeerCertificates[1:] {
                opts.Intermediates.AddCert(cert)
            }
            _, err := cs.PeerCertificates[0].Verify(opts)
            return err
        },
    }, nil
}

func clientOptions() (*options.ClientOptions, error) {
    tlsConfig, err := haTLS()
    if err != nil {
        return nil, err
    }
    return options.Client().
        ApplyURI(mongoURI).
        SetTLSConfig(tlsConfig).
        SetAuth(options.Credential{
            Username:   "catalog_app",
            Password:   os.Getenv("DB_PASSWORD"),
            AuthSource: "admin",
        }).
        SetConnectTimeout(5 * time.Second).
        SetServerSelectionTimeout(15 * time.Second), nil
}

func main() {
    if err := run(); err != nil {
        log.Fatal(err)
    }
}

func run() error {
    opts, err := clientOptions()
    if err != nil {
        return err
    }
    client, err := mongo.Connect(opts)
    if err != nil {
        return err
    }
    defer client.Disconnect(context.Background())

    ctx, cancel := context.WithTimeout(context.Background(), 20*time.Second)
    defer cancel()

    var product bson.M
    err = client.Database("catalog").Collection("products").
        FindOne(ctx, bson.D{{Key: "sku", Value: "A-100"}}).
        Decode(&product)
    if err != nil {
        return err
    }
    fmt.Println(product)
    return nil
}
