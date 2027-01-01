# Redis and Valkey: C++ redis-plus-plus

From the [Stratum CC Developer Guide: Redis and Valkey](https://stratumcc.com/assets/docs/stratum-cc-developer-guide-redis-valkey.pdf) (chapter 3). Every file in this folder was run against a real Stratum CC cluster through its HA endpoint. Addresses are documentation examples (192.0.2.x); passwords come from the environment.


redis-plus-plus (on hiredis) must be built with `-DREDIS_PLUS_PLUS_USE_TLS=ON` and hiredis with TLS (`libhiredis_ssl`). hiredis checks the certificate chain against the CA file and does not compare the host name, so the same options work directly and through the HA address. The example needs C++20 (`starts_with`).

### 1. Core driver with retries (sw::redis (redis++))

**`connect.cpp`**

```cpp
#include <sw/redis++/redis++.h>

#include <algorithm>
#include <chrono>
#include <cstdlib>
#include <iostream>
#include <string>
#include <string_view>
#include <thread>

using namespace sw::redis;
using namespace std::chrono_literals;

constexpr const char *HOST = "192.0.2.50"; // HA endpoint
constexpr int PORT = 6379;
constexpr const char *CA_FILE = "/etc/myapp/certs/session-cache-ca.crt";
constexpr int MAX_ATTEMPTS = 5;

Redis connect() {
    const char *password = std::getenv("REDIS_PASSWORD");

    ConnectionOptions opts;
    opts.host = HOST;
    opts.port = PORT;
    opts.password = password ? password : "";
    opts.tls.enabled = true;
    opts.tls.cacert = CA_FILE; // the chain is checked against the CA
    opts.connect_timeout = 3s;
    opts.socket_timeout = 3s;

    ConnectionPoolOptions pool_opts;
    pool_opts.size = 4;
    return Redis(opts, pool_opts);
}

bool is_transient(const Error &err) {
    if (dynamic_cast<const IoError *>(&err) != nullptr || // includes timeouts
        dynamic_cast<const ClosedError *>(&err) != nullptr) {
        return true;
    }
    const std::string_view message = err.what();
    for (std::string_view code : {"READONLY", "LOADING", "MASTERDOWN"}) {
        if (message.starts_with(code)) {
            return true;
        }
    }
    return false;
}

template <typename Command> auto with_retry(Command command) {
    auto delay = std::chrono::milliseconds(500);
    for (int attempt = 1;; ++attempt) {
        try {
            return command();
        } catch (const Error &err) {
            if (!is_transient(err) || attempt >= MAX_ATTEMPTS) {
                throw;
            }
        }
        std::this_thread::sleep_for(delay);
        delay = std::min(delay * 2, std::chrono::milliseconds(8000));
    }
}

int main() {
    try {
        auto redis = connect();
        const std::string request_id = "7f3c9a1e"; // once per business action
        const bool first = with_retry([&] {
            return redis.set("req:" + request_id, "done", 24h,
                             UpdateType::NOT_EXIST);
        });
        // Replication is asynchronous: wait up to 1 s for one replica.
        const auto replicas = redis.command<long long>("WAIT", 1, 1000);
        std::cout << (first ? "recorded" : "already done")
                  << ", replicas: " << replicas << "\n";
    } catch (const Error &err) {
        std::cerr << "Redis error: " << err.what() << "\n";
        return 1;
    }
    return 0;
}
```

The pool opens a new connection after a broken one, so the next attempt reaches the current master through the HA address.

> [!NOTE]
> **Other ways to connect**
>
> Without an HA endpoint, `SentinelOptions` with the three Sentinels (port 26379), its own `tls` block and password, passed as `Redis(sentinel, "stratum", Role::MASTER, opts, pool_opts)`, asks the Sentinels for the master.

---

[All languages for Redis and Valkey](../README.md) · [All databases](../../README.md) · Never lose the data: it is the main principle of Stratum CC.
