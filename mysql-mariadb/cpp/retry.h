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
