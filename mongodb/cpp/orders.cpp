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
