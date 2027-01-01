# Percona XtraDB Cluster and MariaDB Galera: C# C# and .NET MySqlConnector, ASP.NET Core, EF Core (Pomelo), .NET Framework 4.8

From the [Stratum CC Developer Guide: Percona XtraDB Cluster and MariaDB Galera](https://stratumcc.com/assets/docs/stratum-cc-developer-guide-mysql-mariadb.pdf) (chapter 3). Every file in this folder was run against a real Stratum CC cluster through its HA endpoint. Addresses are documentation examples (192.0.2.x); passwords come from the environment.


MySqlConnector 2.x (MIT licensed ADO.NET driver) reads a PEM CA file and has a true `VerifyCA` mode. Pomelo.EntityFrameworkCore.MySql builds on it; pick the Pomelo version that matches your EF Core major version. The examples use .NET 8 or later.

### 1. Core driver (MySqlConnector)

**`Program.cs`**

```csharp
using MySqlConnector;

const string CaFile = "/etc/myapp/certs/orders-galera-ca.crt";

var builder = new MySqlConnectionStringBuilder
{
    Server = "192.0.2.50",
    Port = 3306,
    Database = "orders",
    UserID = "orders_app",
    Password = Environment.GetEnvironmentVariable("DB_PASSWORD"),
    // The HA address is not in the node certificates: chain check only.
    SslMode = MySqlSslMode.VerifyCA,
    SslCa = CaFile,
    ConnectionTimeout = 5, // seconds
    DefaultCommandTimeout = 30,
};

try
{
    await using var conn = new MySqlConnection(builder.ConnectionString);
    await conn.OpenAsync();
    await using var cmd = new MySqlCommand("SELECT @@hostname", conn);
    Console.WriteLine($"Connected to {await cmd.ExecuteScalarAsync()}");
    return 0;
}
catch (MySqlException ex)
{
    Console.Error.WriteLine($"Database error {ex.Number}: {ex.Message}");
    return 1;
}
```

### 2. Resiliency (retry on transient errors)

**`Db.cs`**

```csharp
using MySqlConnector;

public static class Db
{
    private const int MaxAttempts = 5;
    private static readonly TimeSpan MaxDelay = TimeSpan.FromSeconds(8);
    private static readonly HashSet<int> TransientCodes =
        [1213, 1205, 1047, 1290, 2006, 2013];

    // A killed or dropped connection arrives as Number 0 with an I/O
    // exception inside, so check for that too.
    public static bool IsTransient(MySqlException ex) =>
        ex.IsTransient
        || TransientCodes.Contains(ex.Number)
        || ex.InnerException is IOException;

    // Runs work in one transaction, again on a transient error.
    public static async Task<T> WithRetry<T>(
        string connectionString,
        Func<MySqlConnection, MySqlTransaction, Task<T>> work)
    {
        var delay = TimeSpan.FromMilliseconds(500);
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await using var conn = new MySqlConnection(connectionString);
                await conn.OpenAsync();
                await using var tx = await conn.BeginTransactionAsync();
                var result = await work(conn, tx);
                await tx.CommitAsync();
                return result;
            }
            catch (MySqlException ex)
                when (attempt < MaxAttempts && IsTransient(ex))
            {
                await Task.Delay(delay);
                delay = delay * 2 > MaxDelay ? MaxDelay : delay * 2;
            }
        }
    }
}
```

Use the tier 1 connection string with `ConnectionLifeTime = 600` added, so pooled connections are renewed after a failover. MySqlConnector pools connections per connection string, so a new `MySqlConnection` per attempt is cheap.

### 3. Framework: ASP.NET Core + EF Core (Pomelo.EntityFrameworkCore.MySql)

**`appsettings.json`**

```json
{
  "Orders": {
    "Server": "192.0.2.50",
    "Database": "orders",
    "UserID": "orders_app",
    "SslCa": "/etc/myapp/certs/orders-galera-ca.crt"
  }
}
```

**`Program.cs`**

```csharp
using Microsoft.EntityFrameworkCore;
using MySqlConnector;

var builder = WebApplication.CreateBuilder(args);
var settings = builder.Configuration.GetSection("Orders");
var connectionString = new MySqlConnectionStringBuilder
{
    Server = settings["Server"],
    Port = 3306,
    Database = settings["Database"],
    UserID = settings["UserID"],
    Password = Environment.GetEnvironmentVariable("DB_PASSWORD"),
    SslMode = MySqlSslMode.VerifyCA,
    SslCa = settings["SslCa"],
    ConnectionTimeout = 5,
    ConnectionLifeTime = 600,
}.ConnectionString;

builder.Services.AddDbContext<OrdersDb>(options => options.UseMySql(
    connectionString,
    ServerVersion.Parse("8.4.0-mysql"), // or "11.4.0-mariadb"
    mysql => mysql.EnableRetryOnFailure(
        maxRetryCount: 5,
        maxRetryDelay: TimeSpan.FromSeconds(8),
        errorNumbersToAdd: [1047, 1290])));

var app = builder.Build();
app.MapGet("/orders/{id:long}", async (long id, OrdersDb db) =>
    await db.Orders.FindAsync(id) is { } order
        ? Results.Ok(order)
        : Results.NotFound());
app.Run();
```

The password stays out of `appsettings.json`. With `EnableRetryOnFailure`, run explicit transactions through `db.Database.CreateExecutionStrategy().ExecuteAsync(...)`. A fixed `ServerVersion` avoids a database round trip at start-up.

### 4..NET Framework 4.8 (Web.config, ASP.NET MVC / Web API, Entity Framework 6)

MySqlConnector (2.x and the current 3.x) still ships `net462`, `net471` and `net48` builds with the same `VerifyCA` and `SslCa` options; Pomelo and EF Core do not run on .NET Framework, and MySqlConnector has no Entity Framework 6 provider, so the example uses plain ADO.NET. Projects default to C# 7.3, so the helper below uses `using` blocks instead of `await using`. The TLS version comes from Windows: target 4.7 or later, do not pin `ServicePointManager.SecurityProtocol`, and make sure the server allows TLS 1.2.

**`Web.config`**

```xml
<configuration>
  <connectionStrings>
    <!-- No password here: the code adds DB_PASSWORD from the environment. -->
    <add name="Orders"
         providerName="MySqlConnector"
         connectionString="Server=192.0.2.50; Port=3306; Database=orders;
           User ID=orders_app; SslMode=VerifyCA;
           SslCa=C:\myapp\certs\orders-galera-ca.crt;
           Connection Timeout=5; Connection Lifetime=600" />
  </connectionStrings>
</configuration>
```

**`OrdersDb.cs`**

```csharp
using System;
using System.Collections.Generic;
using System.Configuration;
using System.Diagnostics;
using System.IO;
using System.Threading;
using MySqlConnector;

public static class OrdersDb
{
    private const int MaxAttempts = 5;
    private static readonly TimeSpan MaxDelay = TimeSpan.FromSeconds(8);
    private static readonly HashSet<int> TransientCodes =
        new HashSet<int> { 1213, 1205, 1047, 1290, 2006, 2013 };
    private static readonly string ConnectionString = Build();

    private static string Build()
    {
        var builder = new MySqlConnectionStringBuilder(ConfigurationManager
            .ConnectionStrings["Orders"].ConnectionString);
        builder.Password = Environment.GetEnvironmentVariable("DB_PASSWORD")
            ?? throw new InvalidOperationException("DB_PASSWORD is not set");
        return builder.ConnectionString;
    }

    private static bool IsTransient(MySqlException ex)
    {
        return ex.IsTransient
            || TransientCodes.Contains(ex.Number)
            || ex.InnerException is IOException;
    }

    // The tier 2 helper in C# 7.3 form.
    public static T WithRetry<T>(
        Func<MySqlConnection, MySqlTransaction, T> work)
    {
        var delay = TimeSpan.FromMilliseconds(500);
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                using (var conn = new MySqlConnection(ConnectionString))
                {
                    conn.Open();
                    using (var tx = conn.BeginTransaction())
                    {
                        var result = work(conn, tx);
                        tx.Commit();
                        return result;
                    }
                }
            }
            catch (MySqlException ex) when (attempt < MaxAttempts
                && IsTransient(ex))
            {
                Thread.Sleep(delay);
                delay = TimeSpan.FromTicks(
                    Math.Min(delay.Ticks * 2, MaxDelay.Ticks));
            }
        }
    }

    // request_id is unique: 1062 means an earlier attempt stored it.
    public static void PlaceOrder(string requestId, string item)
    {
        try
        {
            WithRetry((conn, tx) =>
            {
                using (var cmd = new MySqlCommand(
                    "INSERT INTO orders (request_id, item) VALUES (@r, @i)",
                    conn, tx))
                {
                    cmd.Parameters.AddWithValue("@r", requestId);
                    cmd.Parameters.AddWithValue("@i", item);
                    return cmd.ExecuteNonQuery();
                }
            });
        }
        catch (MySqlException ex) when (ex.Number == 1062)
        {
            Trace.TraceInformation("Order {0} already stored", requestId);
        }
    }
}
```

An MVC or Web API controller calls `OrdersDb.PlaceOrder(...)`. Teams that must stay on Entity Framework 6 use Oracle's `MySql.Data.EntityFramework` provider, which takes the same `SslMode=VerifyCA` and `SslCa` keys.

> [!NOTE]
> **Other ways to connect**
>
> MySqlConnector also takes a list of node addresses (`Server=192.0.2.11,192.0.2.12,192.0.2.13;LoadBalance=FailOver`) and, with `SslMode=VerifyFull`, tries them in order. This works and is supported, but it is not the default in this guide. Consider it only when the cluster has no HA endpoint.

---

[All languages for Percona XtraDB Cluster and MariaDB Galera](../README.md) · [All databases](../../README.md) · Never lose the data: it is the main principle of Stratum CC.
