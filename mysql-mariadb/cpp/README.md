# Percona XtraDB Cluster and MariaDB Galera: C++ MySQL Connector/C++ (classic protocol API)

From the [Stratum CC Developer Guide: Percona XtraDB Cluster and MariaDB Galera](https://stratumcc.com/assets/docs/stratum-cc-developer-guide-mysql-mariadb.pdf) (chapter 3). Every file in this folder was run against a real Stratum CC cluster through its HA endpoint. Addresses are documentation examples (192.0.2.x); passwords come from the environment.


The example uses MySQL Connector/C++ 8.0.29 or later (9.x current) with its JDBC-style API on the classic protocol, port 3306. It works with both servers. The X DevAPI of the same library needs the X Protocol port, which the HA address does not serve.

### 1. Core driver (mysql-connector-c++ (jdbc.h))

**`connect.cpp`**

```cpp
#include <cstdlib>
#include <iostream>
#include <memory>
#include <stdexcept>

#include <mysql/jdbc.h>

namespace db {

const char *const DB_HOST = "tcp://192.0.2.50:3306";
const char *const DB_NAME = "orders";
const char *const DB_USER = "orders_app";
const char *const CA_FILE = "/etc/myapp/certs/orders-galera-ca.crt";

std::unique_ptr<sql::Connection> connect() {
    const char *password = std::getenv("DB_PASSWORD");
    if (password == nullptr) {
        throw std::runtime_error("DB_PASSWORD is not set");
    }

    sql::ConnectOptionsMap opts;
    opts["hostName"] = sql::SQLString(DB_HOST);
    opts["userName"] = sql::SQLString(DB_USER);
    opts["password"] = sql::SQLString(password);
    opts["schema"] = sql::SQLString(DB_NAME);
    // The HA address is not in the node certificates: chain check only.
    opts["OPT_SSL_MODE"] = static_cast<int>(sql::SSL_MODE_VERIFY_CA);
    opts["sslCA"] = sql::SQLString(CA_FILE);
    opts["OPT_CONNECT_TIMEOUT"] = 5; // seconds
    opts["OPT_READ_TIMEOUT"] = 30;

    sql::Driver *driver = sql::mysql::get_mysql_driver_instance();
    return std::unique_ptr<sql::Connection>(driver->connect(opts));
}

} // namespace db

int main() {
    try {
        auto conn = db::connect();
        std::unique_ptr<sql::Statement> stmt(conn->createStatement());
        std::unique_ptr<sql::ResultSet> rs(
            stmt->executeQuery("SELECT @@hostname"));
        if (rs->next()) {
            std::cout << "Connected to " << rs->getString(1) << "\n";
        }
        return 0;
    } catch (const sql::SQLException &e) {
        std::cerr << "Database error " << e.getErrorCode() << ": "
                  << e.what() << "\n";
        return 1;
    } catch (const std::exception &e) {
        std::cerr << e.what() << "\n";
        return 1;
    }
}
```

TLS options go in the options map: the legacy API does not read them from a URI string. MariaDB Connector/C++ is an alternative with a similar JDBC-style API.

### 2. Retry helper (retry.h, linked with connect.cpp)

**`retry.h`**

```cpp
#pragma once

#include <algorithm>
#include <chrono>
#include <memory>
#include <set>
#include <thread>

#include <mysql/jdbc.h>

namespace db {

std::unique_ptr<sql::Connection> connect(); // from connect.cpp

inline bool isTransient(const sql::SQLException &e) {
    static const std::set<int> codes{1213, 1205, 1047, 1290, 2006, 2013};
    return codes.count(e.getErrorCode()) > 0;
}

// Runs work(conn) in one transaction on a new connection, again on a
// transient error. Closing the connection rolls back an open transaction.
template <typename Work> auto withRetry(Work work) {
    using namespace std::chrono_literals;
    constexpr int maxAttempts = 5;
    std::chrono::milliseconds delay = 500ms;
    for (int attempt = 1;; ++attempt) {
        try {
            auto conn = connect();
            conn->setAutoCommit(false);
            auto result = work(*conn);
            conn->commit();
            return result;
        } catch (const sql::SQLException &e) {
            if (attempt >= maxAttempts || !isTransient(e)) {
                throw;
            }
            std::this_thread::sleep_for(delay);
            delay = std::min<std::chrono::milliseconds>(delay * 2, 8s);
        }
    }
}

} // namespace db
```

`work` returns a value (for example the number of rows written). Pair business writes with a unique `request_id` and treat error 1062 as "already stored".

> [!NOTE]
> **Other ways to connect**
>
> Connecting to one node address works and is supported, with `sql::SSL_MODE_VERIFY_IDENTITY` for full verification. The connector does not move to another node by itself, so it is not the default in this guide; consider it only when the cluster has no HA endpoint.

---

[All languages for Percona XtraDB Cluster and MariaDB Galera](../README.md) · [All databases](../../README.md) · Never lose the data: it is the main principle of Stratum CC.
