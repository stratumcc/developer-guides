#pragma once

#include <cstdlib>
#include <pqxx/pqxx>
#include <stdexcept>
#include <string>

inline const std::string CA_FILE = "/etc/myapp/certs/billing-pg-ca.crt";
inline const std::string CONNINFO =
    "host=192.0.2.50 port=5432 dbname=billing user=billing_app "
    "sslmode=verify-ca sslrootcert=" + CA_FILE + " connect_timeout=5";

// A libpq value with spaces or quotes in it must be quoted.
inline std::string quote(const std::string &value) {
    std::string out = "'";
    for (char c : value) {
        if (c == '\'' || c == '\\') {
            out += '\\';
        }
        out += c;
    }
    return out + "'";
}

inline pqxx::connection connect() {
    const char *password = std::getenv("DB_PASSWORD");
    if (password == nullptr) {
        throw std::runtime_error("DB_PASSWORD is not set");
    }
    return pqxx::connection{CONNINFO + " password=" + quote(password)};
}
