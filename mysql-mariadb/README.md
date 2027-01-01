# Developer guide: Percona XtraDB Cluster and MariaDB Galera

<a href="https://stratumcc.com/assets/docs/stratum-cc-developer-guide-mysql-mariadb.pdf"><img src="../images/mysql-mariadb-cover.webp" alt="Cover of the Stratum CC Developer Guide: Percona XtraDB Cluster and MariaDB Galera" width="260" align="right"></a>

Sample code to connect applications to a Percona XtraDB Cluster and MariaDB Galera cluster that Stratum CC runs: verified TLS with the cluster's own CA, one HA address that always leads to the writable node, and retries that never write twice.

**The full guide:** [PDF](https://stratumcc.com/assets/docs/stratum-cc-developer-guide-mysql-mariadb.pdf) · [search every page](https://stratumcc.com/developers-guide/)

| Language | Drivers and frameworks |
| --- | --- |
| [PHP](php/) | PHP mysqli, PDO MySQL and Laravel |
| [Java](java/) | Java Connector/J, MariaDB Connector/J, HikariCP and Spring Boot |
| [Python](python/) | Python PyMySQL, mysqlclient, SQLAlchemy and Django |
| [JavaScript (Node.js)](nodejs/) | JavaScript Node.js mysql2, Express and Sequelize |
| [Go](go/) | Go go-sql-driver/mysql, database/sql and GORM |
| [Rust](rust/) | Rust sqlx and Axum |
| [C# and .NET](dotnet/) | C# C# and .NET MySqlConnector, ASP.NET Core, EF Core (Pomelo), .NET Framework 4.8 |
| [C++](cpp/) | C++ MySQL Connector/C++ (classic protocol API) |
| [Ruby](ruby/) | Ruby mysql2, Trilogy and Rails |

## Before you run the code

1. **Trust the cluster CA.** Copy the cluster's CA certificate from any database server over SSH, or download it in the Stratum CC console under Settings > Connection. Give it to your driver; only real nodes of your cluster pass the check.
2. **Use an application user** with only the rights the application needs. Keep its password in a secret store or an environment variable, never in the code.
3. **Connect to the HA endpoint**, the one virtual IP of the cluster. Other ways to connect are noted at the end of each language.
4. **Retry the whole transaction** after a broken connection, with backoff, and protect business writes with an idempotency key.

> Never lose the data: it is the main principle of Stratum CC.
