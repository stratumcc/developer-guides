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
