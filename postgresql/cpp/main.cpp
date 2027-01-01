#include <cstdlib>
#include <exception>
#include <iostream>
#include <string>

#include "db.hpp"

int main() {
    try {
        pqxx::connection conn = connect();
        pqxx::work tx{conn};
        auto [node, standby] = tx.query1<std::string, bool>(
            "SELECT host(inet_server_addr()), pg_is_in_recovery()");
        tx.commit();
        std::cout << "Connected to " << node << " (standby: " << std::boolalpha
                  << standby << ")\n";
    } catch (const std::exception &e) {
        std::cerr << "Connection failed: " << e.what() << '\n';
        return EXIT_FAILURE;
    }
    return EXIT_SUCCESS;
}
