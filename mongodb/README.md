# Developer guide: MongoDB and Percona Server for MongoDB

<a href="https://stratumcc.com/assets/docs/stratum-cc-developer-guide-mongodb.pdf"><img src="../images/mongodb-cover.webp" alt="Cover of the Stratum CC Developer Guide: MongoDB and Percona Server for MongoDB" width="260" align="right"></a>

Sample code to connect applications to a MongoDB and Percona Server for MongoDB cluster that Stratum CC runs: verified TLS with the cluster's own CA, one HA address that always leads to the writable node, and retries that never write twice.

**The full guide:** [PDF](https://stratumcc.com/assets/docs/stratum-cc-developer-guide-mongodb.pdf) · [search every page](https://stratumcc.com/developers-guide/)

| Language | Drivers and frameworks |
| --- | --- |
| [PHP](php/) | PHP mongodb extension, mongodb/mongodb library and Laravel |
| [Java](java/) | Java MongoDB Java sync driver and Spring Boot |
| [Python](python/) | Python PyMongo and Django |
| [JavaScript (Node.js)](nodejs/) | JavaScript Node.js driver, Express and Mongoose |
| [Go](go/) | Go mongo-go-driver v2 and Gin |
| [Rust](rust/) | Rust mongodb crate and Axum |
| [C# and .NET](dotnet/) | C# and .NET MongoDB.Driver, ASP.NET Core, EF Core and .NET Framework 4.8 |
| [C++](cpp/) | C++ mongocxx driver |
| [Ruby](ruby/) | Ruby mongo gem and Rails with Mongoid |

## Before you run the code

1. **Trust the cluster CA.** Copy the cluster's CA certificate from any database server over SSH, or download it in the Stratum CC console under Settings > Connection. Give it to your driver; only real nodes of your cluster pass the check.
2. **Use an application user** with only the rights the application needs. Keep its password in a secret store or an environment variable, never in the code.
3. **Connect to the HA endpoint**, the one virtual IP of the cluster. Other ways to connect are noted at the end of each language.
4. **Retry the whole transaction** after a broken connection, with backoff, and protect business writes with an idempotency key.

> Never lose the data: it is the main principle of Stratum CC.
