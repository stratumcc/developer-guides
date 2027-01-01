# Microsoft SQL Server: C# C# and .NET Microsoft.Data.SqlClient, EF Core and Entity Framework 6

From the [Stratum CC Developer Guide: Microsoft SQL Server](https://stratumcc.com/assets/docs/stratum-cc-developer-guide-sql-server.pdf) (chapter 3). Every file in this folder was run against a real Stratum CC cluster through its HA endpoint. Addresses are documentation examples (192.0.2.x); passwords come from the environment.


Microsoft.Data.SqlClient 6.1 or later, with EF Core 8 or later and `Microsoft.EntityFrameworkCore.SqlServer`. On .NET 8 and 9 use 6.1 or 7.x (the 8.x packages target only .NET 10 and .NET Framework). EF Core 8 and 9 bring SqlClient 5.1, which checks the certificates of Stratum CC 1.9.234 and later but not those of older releases, so add `Microsoft.Data.SqlClient` 6.1 or later to the project as well. Tier 4 covers the classic .NET Framework 4.8. Do not use the old `System.Data.SqlClient`: it has no `Encrypt=Strict`.

### 1. Core driver (Microsoft.Data.SqlClient)

**`Program.cs`**

```csharp
using System.Data;
using Microsoft.Data.SqlClient;

const string HaAddress = "tcp:192.0.2.50,1433"; // Stratum HA address

var csb = new SqlConnectionStringBuilder
{
    DataSource = HaAddress,
    InitialCatalog = "erp",
    UserID = "erp_app",
    Password = Environment.GetEnvironmentVariable("DB_PASSWORD")
        ?? throw new InvalidOperationException("DB_PASSWORD is not set"),
    Encrypt = SqlConnectionEncryptOption.Strict,
    TrustServerCertificate = false,
    ConnectTimeout = 5,
    ApplicationName = "erp-api",
};

try
{
    await using var conn = new SqlConnection(csb.ConnectionString);
    await conn.OpenAsync();
    await using var cmd = new SqlCommand(
        "SELECT name FROM dbo.customers WHERE id = @id", conn);
    cmd.Parameters.Add("@id", SqlDbType.Int).Value = 42;
    var name = await cmd.ExecuteScalarAsync() as string;
    Console.WriteLine(name ?? "not found");
    return 0;
}
catch (SqlException ex)
{
    Console.Error.WriteLine($"query failed: {ex.Message}");
    return 1;
}
```

### 2. Resiliency (ConnectRetryCount and a transaction retry)

**`Db.cs`**

```csharp
using Microsoft.Data.SqlClient;

public static class Db
{
    private const int MaxAttempts = 5;

    // -2 is a client-side timeout; the rest are failover and deadlock errors.
    private static readonly HashSet<int> TransientCodes =
        [233, 596, 976, 978, 983, 1205, 3906, 4060, 10053, 10054, -2];

    public static bool IsTransient(SqlException ex) =>
        TransientCodes.Contains(ex.Number);

    public static async Task<T> WithRetryAsync<T>(
        string connectionString,
        Func<SqlConnection, SqlTransaction, Task<T>> work)
    {
        var delaySeconds = 0.5;
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await using var conn = new SqlConnection(connectionString);
                await conn.OpenAsync();
                await using var tx =
                    (SqlTransaction)await conn.BeginTransactionAsync();
                var result = await work(conn, tx);
                await tx.CommitAsync();
                return result;
            }
            catch (SqlException ex)
                when (IsTransient(ex) && attempt < MaxAttempts)
            {
                await Task.Delay(TimeSpan.FromSeconds(delaySeconds));
                delaySeconds = Math.Min(delaySeconds * 2, 8);
            }
        }
    }
}
```

Set `ConnectRetryCount = 3` on the connection string builder as well: it reconnects a pooled connection that broke while idle. It does not repeat a transaction that was running, which is why the helper exists.

### 3. Framework: ASP.NET Core and EF Core (appsettings.json, Program.cs)

**`appsettings.json`**

```json
{
  "ConnectionStrings": {
    "Erp": "Server=tcp:192.0.2.50,1433;Database=erp;User ID=erp_app"
  }
}
```

**`Program.cs`**

```csharp
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

var csb = new SqlConnectionStringBuilder(
    builder.Configuration.GetConnectionString("Erp"))
{
    Password = Environment.GetEnvironmentVariable("DB_PASSWORD"),
    Encrypt = SqlConnectionEncryptOption.Strict,
    TrustServerCertificate = false,
    ConnectTimeout = 5,
    ConnectRetryCount = 3,
};

builder.Services.AddDbContext<ErpContext>(options =>
    options.UseSqlServer(csb.ConnectionString, sql =>
        sql.EnableRetryOnFailure(
            maxRetryCount: 4,
            maxRetryDelay: TimeSpan.FromSeconds(8),
            errorNumbersToAdd: [596, 976, 978, 983, 3906])));

var app = builder.Build();

app.MapPost("/orders", async (ErpContext db, Order order) =>
{
    var strategy = db.Database.CreateExecutionStrategy();
    await strategy.ExecuteAsync(async () =>
    {
        // OrderKey has a unique index: a repeated request inserts nothing.
        if (!await db.Orders.AnyAsync(o => o.OrderKey == order.OrderKey))
        {
            db.Orders.Add(order);
            await db.SaveChangesAsync();
        }
    });
    return Results.Created($"/orders/{order.OrderKey}", order);
});

app.Run();

public class Order
{
    public int Id { get; set; }
    [Column("order_key")]
    public Guid OrderKey { get; set; }
    public decimal Total { get; set; }
}

public class ErpContext(DbContextOptions<ErpContext> options)
    : DbContext(options)
{
    public DbSet<Order> Orders => Set<Order>();
}
```

`EnableRetryOnFailure` already treats connection resets, `1205` and `4060` as transient; `errorNumbersToAdd` adds the availability group role errors, and `maxRetryCount: 4` gives 5 attempts in total. Work that must run again as one unit goes inside `CreateExecutionStrategy().ExecuteAsync`, as shown.

### 4. .NET Framework 4.8 (Web.config, ASP.NET MVC / Web API, Entity Framework 6)

Microsoft.Data.SqlClient (6.1 or later, as above) supports .NET Framework 4.6.2 and later, and Entity Framework 6 uses it from EF 6.5 through the `Microsoft.EntityFramework.SqlServer` package. The built-in `System.Data.SqlClient` is the older provider: it knows only `Encrypt=True` / `False`, has no `Encrypt=Strict` and gets no new features. Move the application to Microsoft.Data.SqlClient rather than switching verification off.

**`Web.config`**

```xml
<configuration>
  <connectionStrings>
    <!-- No password here: the code adds it from the environment. -->
    <add name="Erp" providerName="Microsoft.Data.SqlClient"
         connectionString="Server=tcp:192.0.2.50,1433;Database=erp;
           User ID=erp_app;Encrypt=Strict;TrustServerCertificate=False;
           Connect Timeout=5" />
  </connectionStrings>
</configuration>
```

**`ErpContext.cs`**

```csharp
using System;
using System.ComponentModel.DataAnnotations.Schema;
using System.Configuration;
using System.Data.Entity;
using System.Data.Entity.SqlServer;
using System.Linq;
using Microsoft.Data.SqlClient;

public class Order
{
    public int Id { get; set; }
    [Column("order_key")]
    public Guid OrderKey { get; set; }
    public decimal Total { get; set; }
}

public class ErpDbConfiguration : MicrosoftSqlDbConfiguration
{
    public ErpDbConfiguration()
    {
        SetExecutionStrategy(
            MicrosoftSqlProviderServices.ProviderInvariantName,
            () => new ErpExecutionStrategy());
    }
}

// 5 attempts, at most 8 s apart, plus the availability group role errors.
public class ErpExecutionStrategy : MicrosoftSqlAzureExecutionStrategy
{
    private static readonly int[] RoleErrors = { 596, 976, 978, 983, 3906 };

    public ErpExecutionStrategy() : base(4, TimeSpan.FromSeconds(8)) { }

    protected override bool ShouldRetryOn(Exception ex) =>
        base.ShouldRetryOn(ex)
        || (ex is SqlException sql && RoleErrors.Contains(sql.Number));
}

[DbConfigurationType(typeof(ErpDbConfiguration))]
public class ErpContext : DbContext
{
    public ErpContext()
        : base(new SqlConnection(ConnectionString()), true) { }

    public DbSet<Order> Orders { get; set; }

    private static string ConnectionString()
    {
        var csb = new SqlConnectionStringBuilder(
            ConfigurationManager.ConnectionStrings["Erp"].ConnectionString);
        csb.Password = Environment.GetEnvironmentVariable("DB_PASSWORD");
        return csb.ConnectionString;
    }
}
```

The retrying strategy repeats each query and each `SaveChanges()` after a transient error; a controller writes with `db.Orders.Add(order); db.SaveChanges();` after checking the `OrderKey`, as in tier 3. EF6 does not allow `BeginTransaction` together with a retrying strategy. Plain ADO.NET code on .NET Framework follows the same retry logic as `Db.WithRetryAsync` in tier 2. To keep the password in Web.config instead of the environment, encrypt the section with `aspnet_regiis -pef connectionStrings`.

> [!NOTE]
> **Other ways to connect**
>
> Connecting to a node directly is supported, but it is not the default in this guide. Consider it only when the cluster has no HA endpoint: connect to the current primary's own address (`tcp:192.0.2.11,1433`) with the same settings, then change the address after every switchover or failover. Reports can read from a secondary's own address with `ApplicationIntent = ApplicationIntent.ReadOnly`.

---

[All languages for Microsoft SQL Server](../README.md) · [All databases](../../README.md) · Never lose the data: it is the main principle of Stratum CC.
