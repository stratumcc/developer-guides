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
