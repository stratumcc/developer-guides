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
