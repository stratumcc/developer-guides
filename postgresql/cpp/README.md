# PostgreSQL: C++ libpqxx

From the [Stratum CC Developer Guide: PostgreSQL](https://stratumcc.com/assets/docs/stratum-cc-developer-guide-postgresql.pdf) (chapter 3). Every file in this folder was run against a real Stratum CC cluster through its HA endpoint. Addresses are documentation examples (192.0.2.x); passwords come from the environment.


libpqxx is the C++ client for PostgreSQL and uses libpq underneath, so the libpq connection string works unchanged. The examples need libpqxx 7.10 or later for `pqxx::params`: 7.10 builds with C++17, libpqxx 8 needs C++20.

### 1. Core driver (libpqxx)

**`db.hpp`**

```cpp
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
```

**`main.cpp`**

```cpp
#include <cstdlib>
#include <exception>
#include <iostream>
#include <string>

#include "db.hpp"

int main() {
    try {
        pqxx::connection conn = connect();
        pqxx::work tx{conn};
        auto [node, standby] = tx.query1<std::string, bool>(
            "SELECT host(inet_server_addr()), pg_is_in_recovery()");
        tx.commit();
        std::cout << "Connected to " << node << " (standby: " << std::boolalpha
                  << standby << ")\n";
    } catch (const std::exception &e) {
        std::cerr << "Connection failed: " << e.what() << '\n';
        return EXIT_FAILURE;
    }
    return EXIT_SUCCESS;
}
```

### 2. Retry helper (libpqxx)

**`payments.cpp`**

```cpp
#include <algorithm>
#include <chrono>
#include <set>
#include <string>
#include <thread>

#include "db.hpp"

namespace {

const std::set<std::string> TRANSIENT{
    "57P01", "57P02", "57P03", "25006", "40001", "40P01"};
constexpr int MAX_ATTEMPTS = 5;

bool is_transient(const pqxx::sql_error &e) {
    const std::string state{e.sqlstate()};
    return state.rfind("08", 0) == 0 || TRANSIENT.count(state) > 0;
}

template <typename Work> void with_retry(Work work) {
    std::chrono::milliseconds delay{500};
    for (int attempt = 1;; ++attempt) {
        try {
            pqxx::connection conn = connect(); // reaches the current primary
            pqxx::work tx{conn};
            work(tx);
            tx.commit();
            return;
        } catch (const pqxx::broken_connection &) {
            if (attempt == MAX_ATTEMPTS) {
                throw;
            }
        } catch (const pqxx::sql_error &e) {
            if (!is_transient(e) || attempt == MAX_ATTEMPTS) {
                throw;
            }
        }
        std::this_thread::sleep_for(delay);
        delay = std::min(delay * 2, std::chrono::milliseconds{8000});
    }
}

} // namespace

void record_payment(const std::string &key, long amount) {
    with_retry([&](pqxx::work &tx) {
        tx.exec("INSERT INTO payments (idempotency_key, amount) "
                "VALUES ($1, $2) ON CONFLICT (idempotency_key) DO NOTHING",
                pqxx::params{key, amount});
    });
}
```

A `pqxx::in_doubt_error` on commit means the outcome is unknown; the idempotency key makes running the write again safe.

> [!NOTE]
> **Other ways to connect**
>
> Without an HA endpoint, the libpq node list works unchanged in libpqxx: `host=192.0.2.11,192.0.2.12,192.0.2.13 target_session_attrs=read-write sslmode=verify-full`.

---

[All languages for PostgreSQL](../README.md) · [All databases](../../README.md) · Never lose the data: it is the main principle of Stratum CC.
