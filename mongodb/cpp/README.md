# MongoDB and Percona Server for MongoDB: C++ mongocxx driver

From the [Stratum CC Developer Guide: MongoDB and Percona Server for MongoDB](https://stratumcc.com/assets/docs/stratum-cc-developer-guide-mongodb.pdf) (chapter 3). Every file in this folder was run against a real Stratum CC cluster through its HA endpoint. Addresses are documentation examples (192.0.2.x); passwords come from the environment.


Use mongocxx 4.x (C++17). TLS options go in the URI. The URI is the only place for the password, so it must be percent-encoded; mongocxx has no helper for that, so the example includes one.

### 1. Core driver (mongocxx)

**`main.cpp`**

```cpp
#include <cctype>
#include <cstdlib>
#include <iostream>
#include <stdexcept>
#include <string>

#include <bsoncxx/builder/basic/document.hpp>
#include <bsoncxx/builder/basic/kvp.hpp>
#include <bsoncxx/json.hpp>
#include <mongocxx/client.hpp>
#include <mongocxx/instance.hpp>
#include <mongocxx/uri.hpp>

using bsoncxx::builder::basic::kvp;
using bsoncxx::builder::basic::make_document;

const std::string kHost = "192.0.2.50:27017";  // HA endpoint
const std::string kCaFile = "/etc/myapp/certs/catalog-mongo-ca.crt";

std::string percent_encode(const std::string& s) {
    static const char* hex = "0123456789ABCDEF";
    std::string out;
    for (unsigned char c : s) {
        if (std::isalnum(c) || c == '-' || c == '.' || c == '_' || c == '~') {
            out += static_cast<char>(c);
        } else {
            out += '%';
            out += hex[c >> 4];
            out += hex[c & 15];
        }
    }
    return out;
}

mongocxx::uri make_uri() {
    const char* password = std::getenv("DB_PASSWORD");
    if (password == nullptr) {
        throw std::runtime_error("DB_PASSWORD is not set");
    }
    return mongocxx::uri{
        "mongodb://catalog_app:" + percent_encode(password) + "@" + kHost +
        "/catalog?directConnection=true&authSource=admin"
        "&tls=true&tlsCAFile=" + kCaFile +
        // Node certificates do not name the HA address: chain only.
        "&tlsAllowInvalidHostnames=true" +
        "&w=majority&retryWrites=true"
        "&connectTimeoutMS=5000&serverSelectionTimeoutMS=15000"};
}

int main() {
    mongocxx::instance instance{};  // exactly one per process
    try {
        mongocxx::client client{make_uri()};
        auto products = client["catalog"]["products"];
        auto product = products.find_one(make_document(kvp("sku", "A-100")));
        std::cout << (product ? bsoncxx::to_json(*product) : "not found")
                  << "\n";
    } catch (const std::exception& e) {
        std::cerr << "MongoDB error: " << e.what() << "\n";
        return 1;
    }
    return 0;
}
```

### 2. Threads and retry helper (mongocxx::pool)

`mongocxx::client` is not thread-safe; a multi-threaded program shares one `mongocxx::pool` and takes a client from it for each thread or request. Add `&maxPoolSize=50` to the URI to size the pool.

**`orders.cpp`**

```cpp
#include <algorithm>
#include <array>
#include <chrono>
#include <string>
#include <thread>

#include <bsoncxx/builder/basic/document.hpp>
#include <bsoncxx/builder/basic/kvp.hpp>
#include <mongocxx/exception/operation_exception.hpp>
#include <mongocxx/exception/server_error_code.hpp>
#include <mongocxx/options/update.hpp>
#include <mongocxx/pool.hpp>

using bsoncxx::builder::basic::kvp;
using bsoncxx::builder::basic::make_document;

constexpr std::array<int, 3> kTransientCodes{10107, 189, 11602};
constexpr int kMaxAttempts = 5;

bool is_transient(const mongocxx::operation_exception& e) {
    // Network errors in a retryable write carry this label.
    if (e.has_error_label("RetryableWriteError")) {
        return true;
    }
    return e.code().category() == mongocxx::server_error_category() &&
           std::find(kTransientCodes.begin(), kTransientCodes.end(),
                     e.code().value()) != kTransientCodes.end();
}

// The driver retries a write once; an election can last longer than that.
template <typename Op>
auto with_retry(Op op) {
    auto delay = std::chrono::milliseconds{500};
    for (int attempt = 1;; ++attempt) {
        try {
            return op();
        } catch (const mongocxx::operation_exception& e) {
            if (attempt >= kMaxAttempts || !is_transient(e)) {
                throw;
            }
            std::this_thread::sleep_for(delay);
            delay = std::min(delay * 2, std::chrono::milliseconds{8000});
        }
    }
}

// The caller makes order_key, so a repeat finds the existing order.
void place_order(mongocxx::pool& pool, const std::string& order_key,
                 const std::string& sku) {
    auto client = pool.acquire();
    auto orders = (*client)["catalog"]["orders"];
    mongocxx::options::update upsert;
    upsert.upsert(true);
    with_retry([&] {
        return orders.update_one(
            make_document(kvp("_id", order_key)),
            make_document(kvp("$setOnInsert",
                              make_document(kvp("sku", sku), kvp("qty", 1)))),
            upsert);
    });
}
```

The program creates the pool once, for example `mongocxx::pool pool{make_uri()};` in `main` after the `mongocxx::instance`.

> [!NOTE]
> **Other ways to connect**
>
> Without an HA endpoint, put the member list in the URI with `replicaSet=catalog-mongo` in place of `directConnection=true`, and drop `tlsAllowInvalidHostnames`: `192.0.2.11:27017,192.0.2.12:27017,192.0.2.13:27017`. The driver then finds the primary and follows elections itself. This works and Stratum's console names it a good choice for drivers that support it; this guide uses the HA endpoint as its one default.

---

[All languages for MongoDB and Percona Server for MongoDB](../README.md) · [All databases](../../README.md) · Never lose the data: it is the main principle of Stratum CC.
