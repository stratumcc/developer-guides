<p align="center"><a href="https://stratumcc.com/developers-guide/"><img src="images/developer-guides.jpg" alt="Stratum CC developer guides: connect your code to every cluster" width="100%"></a></p>

<h1 align="center">Stratum CC developer guides</h1>
<p align="center"><b>Tested code to connect applications to PostgreSQL, MySQL / MariaDB, Redis / Valkey, MongoDB and SQL Server clusters run by Stratum CC</b></p>
<p align="center"><a href="https://stratumcc.com/resources/#releases"><img src="https://img.shields.io/badge/release-1.9.243-6d4aff?style=for-the-badge" alt="Latest release"></a> <a href="https://docs.stratumcc.com/"><img src="https://img.shields.io/badge/docs-docs.stratumcc.com-2dd4bf?style=for-the-badge" alt="Documentation"></a> <a href="https://stratumcc.com/"><img src="https://img.shields.io/badge/web-stratumcc.com-1e1b4b?style=for-the-badge" alt="Website"></a></p>

Each folder holds the sample code of one chapter of the free [developer guides](https://stratumcc.com/developers-guide/): core driver first, then the connection pool, then the framework. Every sample connects through the cluster's **Stratum HA** (one virtual IP that always leads to the node that takes writes), checks the server certificate against the **cluster's own CA**, and retries a failed transaction without writing it twice. Every sample was run against real clusters on Stratum CC 1.9.243.

> **Never lose the data: it is the main principle of Stratum CC.**

| Language | [PostgreSQL](postgresql/) | [MySQL / MariaDB](mysql-mariadb/) | [Redis](redis-valkey/) | [MongoDB](mongodb/) | [Microsoft SQL Server](sql-server/) |
| --- | :---: | :---: | :---: | :---: | :---: |
| PHP | [code](postgresql/php/) | [code](mysql-mariadb/php/) | [code](redis-valkey/php/) | [code](mongodb/php/) | [code](sql-server/php/) |
| Java | [code](postgresql/java/) | [code](mysql-mariadb/java/) | [code](redis-valkey/java/) | [code](mongodb/java/) | [code](sql-server/java/) |
| Python | [code](postgresql/python/) | [code](mysql-mariadb/python/) | [code](redis-valkey/python/) | [code](mongodb/python/) | [code](sql-server/python/) |
| JavaScript (Node.js) | [code](postgresql/nodejs/) | [code](mysql-mariadb/nodejs/) | [code](redis-valkey/nodejs/) | [code](mongodb/nodejs/) | [code](sql-server/nodejs/) |
| Go | [code](postgresql/go/) | [code](mysql-mariadb/go/) | [code](redis-valkey/go/) | [code](mongodb/go/) | [code](sql-server/go/) |
| Rust | [code](postgresql/rust/) | [code](mysql-mariadb/rust/) | [code](redis-valkey/rust/) | [code](mongodb/rust/) | [code](sql-server/rust/) |
| C# and .NET | [code](postgresql/dotnet/) | [code](mysql-mariadb/dotnet/) | [code](redis-valkey/dotnet/) | [code](mongodb/dotnet/) | [code](sql-server/dotnet/) |
| C++ | [code](postgresql/cpp/) | [code](mysql-mariadb/cpp/) | [code](redis-valkey/cpp/) | [code](mongodb/cpp/) | [code](sql-server/cpp/) |
| Ruby | [code](postgresql/ruby/) | [code](mysql-mariadb/ruby/) | [code](redis-valkey/ruby/) | [code](mongodb/ruby/) | [code](sql-server/ruby/) |

## The PDF guides

| Guide | Code |
| --- | --- |
| [PostgreSQL](https://stratumcc.com/assets/docs/stratum-cc-developer-guide-postgresql.pdf) | [postgresql/](postgresql/) |
| [Percona XtraDB Cluster and MariaDB Galera](https://stratumcc.com/assets/docs/stratum-cc-developer-guide-mysql-mariadb.pdf) | [mysql-mariadb/](mysql-mariadb/) |
| [Redis and Valkey](https://stratumcc.com/assets/docs/stratum-cc-developer-guide-redis-valkey.pdf) | [redis-valkey/](redis-valkey/) |
| [MongoDB and Percona Server for MongoDB](https://stratumcc.com/assets/docs/stratum-cc-developer-guide-mongodb.pdf) | [mongodb/](mongodb/) |
| [Microsoft SQL Server](https://stratumcc.com/assets/docs/stratum-cc-developer-guide-sql-server.pdf) | [sql-server/](sql-server/) |

The PDFs are also attached to the [latest release](https://github.com/stratumcc/developer-guides/releases/latest). They explain what each line does, the TLS options of every driver, which errors to retry, and what to do at a failover or a DR switchover.

## Using the samples

- Addresses are documentation examples: `192.0.2.50` is Stratum HA, `192.0.2.11` to `192.0.2.13` are nodes. Replace them with yours.
- Passwords come from environment variables. Never put a password in code or in a repository.
- Files marked as fragments go into your own project file (for example `config/database.php`).
- The code is free to copy into your own projects: see [LICENSE](LICENSE).

Questions: support@stratumcc.com · Product: [https://github.com/stratumcc/stratum-cc](https://github.com/stratumcc/stratum-cc)

---

<p align="center"><a href="https://stratumcc.com/">Website</a> · <a href="https://docs.stratumcc.com/">Documentation</a> · <a href="https://download.stratumcc.com/stratum/">Downloads</a> · <a href="https://stratumcc.com/developers-guide/">Developer guides</a> · <a href="https://stratumcc.com/contact/">Contact</a></p>
