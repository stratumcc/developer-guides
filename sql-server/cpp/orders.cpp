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
