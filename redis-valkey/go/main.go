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

    "github.com/redis/go-redis/v9"
)

const (
    addr   = "192.0.2.50:6379" // HA endpoint: always the current master
    caFile = "/etc/myapp/certs/session-cache-ca.crt"
)

// tlsConfig checks the certificate chain against the cluster CA. Node
// certificates do not name the HA address, so the name is not checked.
func tlsConfig() (*tls.Config, error) {
    pem, err := os.ReadFile(caFile)
    if err != nil {
        return nil, err
    }
    roots := x509.NewCertPool()
    if !roots.AppendCertsFromPEM(pem) {
        return nil, fmt.Errorf("no certificate found in %s", caFile)
    }
    return &tls.Config{
        MinVersion:         tls.VersionTLS12,
        InsecureSkipVerify: true, // replaced by VerifyConnection below
        VerifyConnection: func(cs tls.ConnectionState) error {
            if len(cs.PeerCertificates) == 0 {
                return errors.New("no server certificate")
            }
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

func connect() (*redis.Client, error) {
    tlsCfg, err := tlsConfig()
    if err != nil {
        return nil, err
    }
    return redis.NewClient(&redis.Options{
        Addr:        addr,
        Password:    os.Getenv("REDIS_PASSWORD"),
        TLSConfig:   tlsCfg,
        DialTimeout: 3 * time.Second,
        ReadTimeout: 3 * time.Second,
    }), nil
}

func run() error {
    rdb, err := connect()
    if err != nil {
        return err
    }
    defer rdb.Close()

    ctx := context.Background()
    if err := rdb.Set(ctx, "greeting", "hello", 0).Err(); err != nil {
        return err
    }
    greeting, err := rdb.Get(ctx, "greeting").Result()
    if err != nil {
        return err
    }
    fmt.Println(greeting)
    return nil
}

func main() {
    if err := run(); err != nil {
        log.Fatal(err)
    }
}
