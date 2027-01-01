# Developer guide: Microsoft SQL Server

<a href="https://stratumcc.com/assets/docs/stratum-cc-developer-guide-sql-server.pdf"><img src="../images/sql-server-cover.webp" alt="Cover of the Stratum CC Developer Guide: Microsoft SQL Server" width="260" align="right"></a>

Sample code to connect applications to a Microsoft SQL Server cluster that Stratum CC runs: verified TLS with the cluster's own CA, one HA address that always leads to the writable node, and retries that never write twice.

**The full guide:** [PDF](https://stratumcc.com/assets/docs/stratum-cc-developer-guide-sql-server.pdf) · [search every page](https://stratumcc.com/developers-guide/)

| Language | Drivers and frameworks |
| --- | --- |
| [PHP](php/) | PHP sqlsrv, PDO_SQLSRV and Laravel |
| [Java](java/) | Java mssql-jdbc, HikariCP and Spring Boot |
| [Python](python/) | Python pyodbc, SQLAlchemy and Django (mssql-django) |
| [JavaScript (Node.js)](nodejs/) | JavaScript Node.js: mssql (tedious), pool and Express |
| [Go](go/) | Go go-mssqldb, database/sql and GORM |
| [Rust](rust/) | Rust tiberius, bb8-tiberius and Axum |
| [C# and .NET](dotnet/) | C# C# and .NET Microsoft.Data.SqlClient, EF Core and Entity Framework 6 |
| [C++](cpp/) | C++ ODBC Driver 18 through nanodbc |
| [Ruby](ruby/) | Ruby tiny_tds and Rails (activerecord-sqlserver-adapter) |

## Before you run the code

1. **Trust the cluster CA.** Copy the cluster's CA certificate from any database server over SSH, or download it in the Stratum CC console under Settings > Connection. Give it to your driver; only real nodes of your cluster pass the check.
2. **Use an application user** with only the rights the application needs. Keep its password in a secret store or an environment variable, never in the code.
3. **Connect to the HA endpoint**, the one virtual IP of the cluster. Other ways to connect are noted at the end of each language.
4. **Retry the whole transaction** after a broken connection, with backoff, and protect business writes with an idempotency key.

> Never lose the data: it is the main principle of Stratum CC.
