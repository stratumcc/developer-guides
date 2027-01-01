package main

import (
    "database/sql"
    "net/url"
    "os"

    _ "github.com/microsoft/go-mssqldb"
)

const (
    haAddress = "192.0.2.50:1433" // Stratum HA address
    caFile    = "/etc/myapp/certs/erp-sqlserver-ca.pem" // see above
    dbName    = "erp"
    dbUser    = "erp_app"
)

// dsn builds the connection URL; url.Values escapes every value.
func dsn() string {
    query := url.Values{}
    query.Set("database", dbName)
    query.Set("encrypt", "strict")
    query.Set("certificate", caFile)
    query.Set("dial timeout", "5")
    query.Set("app name", "erp-api")
    u := url.URL{
        Scheme:   "sqlserver",
        User:     url.UserPassword(dbUser, os.Getenv("DB_PASSWORD")),
        Host:     haAddress,
        RawQuery: query.Encode(),
    }
    return u.String()
}

func connect() (*sql.DB, error) {
    return sql.Open("sqlserver", dsn())
}
