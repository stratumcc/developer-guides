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
