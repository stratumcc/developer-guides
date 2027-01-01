package main

import (
    "crypto/tls"
    "crypto/x509"
    "database/sql"
    "errors"
    "fmt"
    "log"
    "os"
    "time"

    "github.com/go-sql-driver/mysql"
)

const (
    haAddr = "192.0.2.50:3306"
    dbName = "orders"
    dbUser = "orders_app"
    caFile = "/etc/myapp/certs/orders-galera-ca.crt"
)

// registerTLS checks the chain against the cluster CA but not the host
// name: the node certificates do not name the HA address.
func registerTLS() error {
    pem, err := os.ReadFile(caFile)
    if err != nil {
        return err
    }
    roots := x509.NewCertPool()
    if !roots.AppendCertsFromPEM(pem) {
        return errors.New("no CA certificate in " + caFile)
    }
    return mysql.RegisterTLSConfig("stratum", &tls.Config{
        MinVersion:         tls.VersionTLS12,
        InsecureSkipVerify: true, // replaced by VerifyConnection below
        VerifyConnection: func(cs tls.ConnectionState) error {
            if len(cs.PeerCertificates) == 0 {
                return errors.New("server sent no certificate")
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
    })
}

func connect() (*sql.DB, error) {
    if err := registerTLS(); err != nil {
        return nil, err
    }
    cfg := mysql.NewConfig()
    cfg.Net = "tcp"
    cfg.Addr = haAddr
    cfg.DBName = dbName
    cfg.User = dbUser
    cfg.Passwd = os.Getenv("DB_PASSWORD")
    cfg.TLSConfig = "stratum"
    cfg.Timeout = 5 * time.Second
    cfg.ReadTimeout = 30 * time.Second
    cfg.WriteTimeout = 30 * time.Second
    cfg.ParseTime = true
    return sql.Open("mysql", cfg.FormatDSN())
}

func main() {
    db, err := connect()
    if err != nil {
        log.Fatal(err)
    }
    defer db.Close()

    var node string
    if err := db.QueryRow("SELECT @@hostname").Scan(&node); err != nil {
        log.Fatalf("query failed: %v", err)
    }
    fmt.Println("Connected to", node)
}
