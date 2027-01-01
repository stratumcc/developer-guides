# Developer guide: Redis and Valkey

<a href="https://stratumcc.com/assets/docs/stratum-cc-developer-guide-redis-valkey.pdf"><img src="../images/redis-valkey-cover.webp" alt="Cover of the Stratum CC Developer Guide: Redis and Valkey" width="260" align="right"></a>

Sample code to connect applications to a Redis and Valkey cluster that Stratum CC runs: verified TLS with the cluster's own CA, one HA address that always leads to the writable node, and retries that never write twice.

**The full guide:** [PDF](https://stratumcc.com/assets/docs/stratum-cc-developer-guide-redis-valkey.pdf) · [search every page](https://stratumcc.com/developers-guide/)

| Language | Drivers and frameworks |
| --- | --- |
| [PHP](php/) | PHP phpredis, Predis and Laravel |
| [Java](java/) | Java Jedis, Lettuce and Spring Boot |
| [Python](python/) | Python redis-py and Django |
| [JavaScript (Node.js)](nodejs/) | JavaScript ioredis, node-redis and Express |
| [Go](go/) | Go go-redis v9 and Gin |
| [Rust](rust/) | Rust redis-rs and Axum |
| [C# and .NET](dotnet/) | C# C# and .NET StackExchange.Redis, ASP.NET Core, .NET Framework 4.8 |
| [C++](cpp/) | C++ redis-plus-plus |
| [Ruby](ruby/) | Ruby redis gem and Rails |

## Before you run the code

1. **Trust the cluster CA.** Copy the cluster's CA certificate from any database server over SSH, or download it in the Stratum CC console under Settings > Connection. Give it to your driver; only real nodes of your cluster pass the check.
2. **Use an application user** with only the rights the application needs. Keep its password in a secret store or an environment variable, never in the code.
3. **Connect to the HA endpoint**, the one virtual IP of the cluster. Other ways to connect are noted at the end of each language.
4. **Retry the whole transaction** after a broken connection, with backoff, and protect business writes with an idempotency key.

> Never lose the data: it is the main principle of Stratum CC.
