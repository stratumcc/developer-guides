# PostgreSQL: C# and .NET Npgsql, ASP.NET Core, EF Core and .NET Framework 4.8

From the [Stratum CC Developer Guide: PostgreSQL](https://stratumcc.com/assets/docs/stratum-cc-developer-guide-postgresql.pdf) (chapter 3). Every file in this folder was run against a real Stratum CC cluster through its HA endpoint. Addresses are documentation examples (192.0.2.x); passwords come from the environment.


Use Npgsql 8 or later and `Npgsql.EntityFrameworkCore.PostgreSQL` for EF Core on modern .NET; .NET Framework 4.8 stays on Npgsql 8.x (tier 4). `SslMode.VerifyCA` checks the chain against `RootCertificate` without the host name check.

### 1. Core driver (Npgsql (ADO.NET))

**`Program.cs`**

```csharp
using Npgsql;

const string CaFile = "/etc/myapp/certs/billing-pg-ca.crt";

var connectionString = new NpgsqlConnectionStringBuilder
{
    Host = "192.0.2.50", // HA endpoint
    Port = 5432,
    Database = "billing",
    Username = "billing_app",
    Password = Environment.GetEnvironmentVariable("DB_PASSWORD"),
    SslMode = SslMode.VerifyCA, // the certificate names the node only
    RootCertificate = CaFile,
    Timeout = 5, // connect timeout in seconds
}.ConnectionString;

try
{
    await using var dataSource = NpgsqlDataSource.Create(connectionString);
    await using var cmd = dataSource.CreateCommand(
        "SELECT host(inet_server_addr()), pg_is_in_recovery()");
    await using var reader = await cmd.ExecuteReaderAsync();
    await reader.ReadAsync();
    var node = reader.GetString(0);
    var standby = reader.GetBoolean(1);
    Console.WriteLine($"Connected to {node} (standby: {standby})");
}
catch (NpgsqlException e)
{
    Console.Error.WriteLine($"Connection failed: {e.Message}");
    return 1;
}

return 0;
```

On Windows, `RootCertificate` takes a path such as `C:\myapp\certs\billing-pg-ca.crt`.

### 2. Resiliency (retry helper)

**`Db.cs`**

```csharp
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Npgsql;

public static class Db
{
    private const int MaxAttempts = 5;

    private static readonly HashSet<string> TransientCodes =
        new HashSet<string>
        {
            "57P01", "57P02", "57P03", "25006", "40001", "40P01",
        };

    public static bool IsTransient(Exception e)
    {
        if (e is PostgresException pg)
        {
            return pg.SqlState.StartsWith("08", StringComparison.Ordinal)
                || TransientCodes.Contains(pg.SqlState);
        }
        return e is NpgsqlException npgsql && npgsql.IsTransient;
    }

    public static async Task<T> WithRetry<T>(
        NpgsqlDataSource dataSource, Func<NpgsqlConnection, Task<T>> work)
    {
        var delay = TimeSpan.FromMilliseconds(500);
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                using (var conn = await dataSource.OpenConnectionAsync())
                using (var tx = conn.BeginTransaction())
                {
                    var result = await work(conn);
                    await tx.CommitAsync();
                    return result;
                }
            }
            catch (Exception e) when (attempt < MaxAttempts && IsTransient(e))
            {
                await Task.Delay(delay);
                delay = TimeSpan.FromSeconds(
                    Math.Min(delay.TotalSeconds * 2, 8));
            }
        }
    }
}
```

Create the data source once per application. Npgsql drops a broken connection from its pool, and the HA endpoint closes every session to a node that stops being the primary, so the next attempt reaches the new primary. The helper uses only C# 7.3 syntax and APIs that Npgsql 8 offers on .NET Framework, so the same file also builds there.

### 3. Framework: ASP.NET Core + EF Core (appsettings.json + Program.cs)

**`appsettings.json`**

```json
{
  "Billing": {
    "Host": "192.0.2.50",
    "Database": "billing",
    "Username": "billing_app",
    "RootCertificate": "/etc/myapp/certs/billing-pg-ca.crt"
  }
}
```

**`Program.cs`**

```csharp
using Microsoft.EntityFrameworkCore;
using Npgsql;

var builder = WebApplication.CreateBuilder(args);
var settings = builder.Configuration.GetSection("Billing");

var connectionString = new NpgsqlConnectionStringBuilder
{
    Host = settings["Host"],
    Port = 5432,
    Database = settings["Database"],
    Username = settings["Username"],
    Password = Environment.GetEnvironmentVariable("DB_PASSWORD"),
    SslMode = SslMode.VerifyCA,
    RootCertificate = settings["RootCertificate"],
    Timeout = 5,
    ConnectionLifetime = 300, // pooled connections live at most five minutes
}.ConnectionString;

builder.Services.AddDbContext<BillingContext>(options =>
    options.UseNpgsql(connectionString, npgsql => npgsql.EnableRetryOnFailure(
        maxRetryCount: 4,
        maxRetryDelay: TimeSpan.FromSeconds(8),
        errorCodesToAdd: ["25006", "57P01", "57P02"])));

var app = builder.Build();

app.MapPost("/payments", async (NewPayment payment, BillingContext db) =>
{
    await db.Database.ExecuteSqlAsync($"""
        INSERT INTO payments (idempotency_key, amount)
        VALUES ({payment.Key}, {payment.Amount})
        ON CONFLICT (idempotency_key) DO NOTHING
        """);
    return Results.StatusCode(StatusCodes.Status201Created);
});

app.Run();

public record NewPayment(string Key, long Amount);

public class BillingContext(DbContextOptions<BillingContext> options)
    : DbContext(options);
```

EF Core turns the interpolated values into parameters. With the retrying strategy on, wrap explicit transactions in `db.Database.CreateExecutionStrategy().ExecuteAsync(...)` so EF Core can run the whole unit again.

### 4..NET Framework 4.8 (Web.config, ASP.NET MVC / Web API, Entity Framework 6)

Npgsql 8.x is the last release that supports .NET Framework (through .NET Standard 2.0), and it takes the same connection string keywords as on modern .NET; the differences are C# 7.3 syntax, `Web.config` in place of `appsettings.json` and Windows paths.

**`Web.config`**

```xml
<?xml version="1.0" encoding="utf-8"?>
<configuration>
  <connectionStrings>
    <!-- No password here: the application adds it from DB_PASSWORD. -->
    <add name="Billing" providerName="Npgsql"
         connectionString="Host=192.0.2.50; Port=5432;
           Database=billing; Username=billing_app; SSL Mode=VerifyCA;
           Root Certificate=C:\myapp\certs\billing-pg-ca.crt;
           Timeout=5; Connection Lifetime=300" />
  </connectionStrings>
</configuration>
```

**`BillingDb.cs`**

```csharp
using System;
using System.Configuration;
using System.Threading.Tasks;
using Npgsql;

public static class BillingDb
{
    // One data source for the whole application: it owns the pool.
    private static readonly NpgsqlDataSource DataSource = Create();

    private static NpgsqlDataSource Create()
    {
        var configured = ConfigurationManager.ConnectionStrings["Billing"];
        var builder = new NpgsqlConnectionStringBuilder(
            configured.ConnectionString)
        {
            Password = Environment.GetEnvironmentVariable("DB_PASSWORD"),
        };
        return NpgsqlDataSource.Create(builder.ConnectionString);
    }

    public static Task<int> RecordPaymentAsync(string key, long amount)
    {
        return Db.WithRetry(DataSource, async conn =>
        {
            using (var cmd = new NpgsqlCommand(
                "INSERT INTO payments (idempotency_key, amount) " +
                "VALUES (@key, @amount) " +
                "ON CONFLICT (idempotency_key) DO NOTHING", conn))
            {
                cmd.Parameters.AddWithValue("key", key);
                cmd.Parameters.AddWithValue("amount", amount);
                return await cmd.ExecuteNonQueryAsync();
            }
        });
    }
}
```

Call `await BillingDb.RecordPaymentAsync(...)` from an MVC or Web API action. Set `DB_PASSWORD` for the IIS application pool, or keep the password in an encrypted `connectionStrings` section (`aspnet_regiis -pe`), never as plain text in the file. Npgsql uses the TLS versions that Windows allows for .NET Framework, which includes TLS 1.2 on a current Windows Server; if the application pins older versions (for example through `ServicePointManager.SecurityProtocol` or registry settings), allow TLS 1.2. For Entity Framework 6, the `EntityFramework6.Npgsql` provider exists, but its last release (6.4.3) was built against Npgsql 4.1, so test it with Npgsql 8 before you rely on it; the ADO.NET code above has no such coupling.

> [!NOTE]
> **Other ways to connect**
>
> Without an HA endpoint, Npgsql takes several hosts and picks the primary: `Host=192.0.2.11,192.0.2.12,192.0.2.13;Target Session Attributes=read-write;SSL Mode=VerifyFull`.

---

[All languages for PostgreSQL](../README.md) · [All databases](../../README.md) · Never lose the data: it is the main principle of Stratum CC.
