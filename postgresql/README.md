# Developer guide: PostgreSQL

<a href="https://stratumcc.com/assets/docs/stratum-cc-developer-guide-postgresql.pdf"><img src="../images/postgresql-cover.webp" alt="Cover of the Stratum CC Developer Guide: PostgreSQL" width="260" align="right"></a>

Sample code to connect applications to a PostgreSQL cluster that Stratum CC runs: verified TLS with the cluster's own CA, one HA address that always leads to the writable node, and retries that never write twice.

**The full guide:** [PDF](https://stratumcc.com/assets/docs/stratum-cc-developer-guide-postgresql.pdf) · [search every page](https://stratumcc.com/developers-guide/)

| Language | Drivers and frameworks |
| --- | --- |
| [PHP](php/) | PHP pgsql extension, PDO pgsql and Laravel |
| [Java](java/) | Java pgjdbc, HikariCP and Spring Boot |
| [Python](python/) | Python psycopg 3, SQLAlchemy and Django |
| [JavaScript (Node.js)](nodejs/) | JavaScript node-postgres (pg), Express and Prisma |
| [Go](go/) | Go pgx v5, pgxpool, GORM and Gin |
| [Rust](rust/) | Rust tokio-postgres, sqlx and Axum |
| [C# and .NET](dotnet/) | C# and .NET Npgsql, ASP.NET Core, EF Core and .NET Framework 4.8 |
| [C++](cpp/) | C++ libpqxx |
| [Ruby](ruby/) | Ruby pg gem and Rails |

## Before you run the code

1. **Trust the cluster CA.** Copy the cluster's CA certificate from any database server over SSH, or download it in the Stratum CC console under Settings > Connection. Give it to your driver; only real nodes of your cluster pass the check.
2. **Use an application user** with only the rights the application needs. Keep its password in a secret store or an environment variable, never in the code.
3. **Connect to the HA endpoint**, the one virtual IP of the cluster. Other ways to connect are noted at the end of each language.
4. **Retry the whole transaction** after a broken connection, with backoff, and protect business writes with an idempotency key.

> Never lose the data: it is the main principle of Stratum CC.
