#include <nanodbc/nanodbc.h>

#include <cstdlib>
#include <iostream>
#include <stdexcept>
#include <string>

// Braces keep ; and = in a value literal; a } inside is written twice.
std::string odbc_quote(const std::string& value)
{
    std::string out = "{";
    for (char c : value) {
        out += c;
        if (c == '}') out += '}';
    }
    return out + "}";
}

std::string connection_string()
{
    const char* password = std::getenv("DB_PASSWORD");
    if (password == nullptr) throw std::runtime_error("DB_PASSWORD is not set");
    return std::string("Driver={ODBC Driver 18 for SQL Server};")
        + "Server=tcp:192.0.2.50,1433;" // Stratum HA address
        + "Database=erp;UID=erp_app;"
        + "Encrypt=strict;TrustServerCertificate=no;"
        + "PWD=" + odbc_quote(password) + ";";
}

int main()
{
    try {
        nanodbc::connection conn(connection_string(), 5); // 5 s login timeout
        nanodbc::statement stmt(
            conn, "SELECT name FROM dbo.customers WHERE id = ?");
        const int id = 42;
        stmt.bind(0, &id);
        nanodbc::result row = stmt.execute();
        std::cout << (row.next() ? row.get<std::string>(0) : "not found")
                  << '\n';
        return 0;
    } catch (const std::exception& e) {
        std::cerr << "query failed: " << e.what() << '\n';
        return 1;
    }
}
