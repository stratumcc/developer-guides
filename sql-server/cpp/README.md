# Microsoft SQL Server: C++ ODBC Driver 18 through nanodbc

From the [Stratum CC Developer Guide: Microsoft SQL Server](https://stratumcc.com/assets/docs/stratum-cc-developer-guide-sql-server.pdf) (chapter 3). Every file in this folder was run against a real Stratum CC cluster through its HA endpoint. Addresses are documentation examples (192.0.2.x); passwords come from the environment.


nanodbc 2.x is a small C++ wrapper over ODBC; with ODBC Driver 18 for SQL Server it gets the same TLS keywords as PHP and Python, and the CA comes from the OS trust store. The plain ODBC C API (`SQLDriverConnect`) takes the same connection string.

### 1. Core driver (nanodbc + ODBC Driver 18)

**`main.cpp`**

```cpp
#include <nanodbc/nanodbc.h>

#include <cstdlib>
#include <iostream>
#include <stdexcept>
#include <string>

// Braces keep ; and = in a value literal; a } inside is written twice.
std::string odbc_quote(const std::string& value)
{
    std::string out = "{";
    for (char c : value) {
        out += c;
        if (c == '}') out += '}';
    }
    return out + "}";
}

std::string connection_string()
{
    const char* password = std::getenv("DB_PASSWORD");
    if (password == nullptr) throw std::runtime_error("DB_PASSWORD is not set");
    return std::string("Driver={ODBC Driver 18 for SQL Server};")
        + "Server=tcp:192.0.2.50,1433;" // Stratum HA address
        + "Database=erp;UID=erp_app;"
        + "Encrypt=strict;TrustServerCertificate=no;"
        + "PWD=" + odbc_quote(password) + ";";
}

int main()
{
    try {
        nanodbc::connection conn(connection_string(), 5); // 5 s login timeout
        nanodbc::statement stmt(
            conn, "SELECT name FROM dbo.customers WHERE id = ?");
        const int id = 42;
        stmt.bind(0, &id);
        nanodbc::result row = stmt.execute();
        std::cout << (row.next() ? row.get<std::string>(0) : "not found")
                  << '\n';
        return 0;
    } catch (const std::exception& e) {
        std::cerr << "query failed: " << e.what() << '\n';
        return 1;
    }
}
```

### 2. Transaction retry (nanodbc::transaction)

**`retry.h`**

```cpp
#pragma once

#include <nanodbc/nanodbc.h>

#include <algorithm>
#include <chrono>
#include <set>
#include <string>
#include <thread>

inline bool is_transient(const nanodbc::database_error& e)
{
    static const std::set<long> codes{
        233, 596, 976, 978, 983, 1205, 3906, 4060, 10053, 10054};
    const std::string state = e.state();
    const std::string text = e.what();
    // ODBC reports a session ended by the server without its number.
    const bool ended = text.find("terminated by the server") != text.npos;
    // SQLSTATE class 08 means the link dropped; HYT00 is a timeout.
    return codes.count(e.native()) > 0 || state.rfind("08", 0) == 0
        || state == "HYT00" || ended;
}

// Runs work(conn) in one transaction on a fresh connection and repeats
// the whole transaction after a transient error.
template <typename Work>
void with_retry(const std::string& conn_str, Work work)
{
    constexpr int max_attempts = 5;
    auto delay = std::chrono::milliseconds(500);
    for (int attempt = 1;; ++attempt) {
        try {
            nanodbc::connection conn(conn_str, 5);
            nanodbc::transaction tx(conn);
            work(conn);
            tx.commit();
            return;
        } catch (const nanodbc::database_error& e) {
            if (!is_transient(e) || attempt >= max_attempts) throw;
            std::this_thread::sleep_for(delay);
            delay = std::min(delay * 2, std::chrono::milliseconds(8000));
        }
    }
}
```

**`orders.cpp`**

```cpp
#include "retry.h"

void add_order(const std::string& conn_str, const std::string& order_key,
               double total)
{
    with_retry(conn_str, [&](nanodbc::connection& conn) {
        nanodbc::statement stmt(
            conn,
            "IF NOT EXISTS (SELECT 1 FROM dbo.orders WHERE order_key = ?) "
            "INSERT INTO dbo.orders (order_key, total) VALUES (?, ?)");
        stmt.bind(0, order_key.c_str());
        stmt.bind(1, order_key.c_str());
        stmt.bind(2, &total);
        stmt.execute();
    });
}
```

A `nanodbc::transaction` that goes out of scope without `commit()` rolls back, so a failed attempt leaves nothing behind. Pass the string from `connection_string()` as `conn_str`.

> [!NOTE]
> **Other ways to connect**
>
> Connecting to a node directly is supported, but it is not the default in this guide. Consider it only when the cluster has no HA endpoint: connect to the current primary's own address (`Server=tcp:192.0.2.11,1433`) with the same settings, then change the address after every switchover or failover. Reports can read from a secondary's own address with `ApplicationIntent=ReadOnly`.

---

[All languages for Microsoft SQL Server](../README.md) · [All databases](../../README.md) · Never lose the data: it is the main principle of Stratum CC.
