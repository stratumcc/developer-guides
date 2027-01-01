# MongoDB and Percona Server for MongoDB: C# and .NET MongoDB.Driver, ASP.NET Core, EF Core and .NET Framework 4.8

From the [Stratum CC Developer Guide: MongoDB and Percona Server for MongoDB](https://stratumcc.com/assets/docs/stratum-cc-developer-guide-mongodb.pdf) (chapter 3). Every file in this folder was run against a real Stratum CC cluster through its HA endpoint. Addresses are documentation examples (192.0.2.x); passwords come from the environment.


Use `MongoDB.Driver` 3.x; tiers 1 to 3 run on .NET 8 or later. The .NET driver ignores `tlsCAFile`: either install the cluster CA in the operating system's trust store (on Linux, copy it to `/usr/local/share/ca-certificates/` and run `update-ca-certificates`), or check it in a `ServerCertificateValidationCallback` as below. `ClusterCa.cs` is shared by tiers 1 to 3.

### 1. Core driver (MongoDB.Driver)

**`ClusterCa.cs`**

```csharp
using System.Net.Security;
using System.Security.Cryptography.X509Certificates;

public static class ClusterCa
{
    // checkName: false for the HA address (certificates name only a node).
    public static RemoteCertificateValidationCallback Validator(
        string caPath, bool checkName)
    {
        // The file can hold two CAs (during a CA renewal, or a DR pair).
        var cas = new X509Certificate2Collection();
        cas.ImportFromPemFile(caPath);
        return (_, cert, _, errors) =>
        {
            if (cert is null)
            {
                return false;
            }
            if (checkName &&
                errors.HasFlag(SslPolicyErrors.RemoteCertificateNameMismatch))
            {
                return false;
            }
            using var chain = new X509Chain();
            chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
            chain.ChainPolicy.CustomTrustStore.AddRange(cas);
            chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
            return chain.Build(new X509Certificate2(cert));
        };
    }
}
```

**`Program.cs`**

```csharp
using MongoDB.Bson;
using MongoDB.Driver;

const string Host = "192.0.2.50:27017"; // HA endpoint
const string CaFile = "/etc/myapp/certs/catalog-mongo-ca.crt";

var password = Environment.GetEnvironmentVariable("DB_PASSWORD")
    ?? throw new InvalidOperationException("DB_PASSWORD is not set");

var settings = MongoClientSettings.FromConnectionString(
    $"mongodb://{Host}/?directConnection=true&tls=true&w=majority" +
    "&connectTimeoutMS=5000&serverSelectionTimeoutMS=15000");
settings.Credential =
    MongoCredential.CreateCredential("admin", "catalog_app", password);
settings.SslSettings = new SslSettings
{
    ServerCertificateValidationCallback =
        ClusterCa.Validator(CaFile, checkName: false),
};

try
{
    using var client = new MongoClient(settings);
    var products = client.GetDatabase("catalog")
        .GetCollection<BsonDocument>("products");
    var product = await products
        .Find(new BsonDocument("sku", "A-100"))
        .FirstOrDefaultAsync();
    Console.WriteLine(product?.ToJson() ?? "not found");
    return 0;
}
catch (Exception e) when (e is MongoException or TimeoutException)
{
    Console.Error.WriteLine($"MongoDB error: {e.Message}");
    return 1;
}
```

### 2. Pool settings and retry helper (MongoClientSettings)

**`Orders.cs`**

```csharp
using MongoDB.Bson;
using MongoDB.Driver;

public static class Orders
{
    private static readonly int[] TransientCodes = [10107, 189, 11602];
    private const int MaxAttempts = 5;

    // One client per application: it holds the connection pool.
    public static MongoClient CreatePooledClient(MongoClientSettings settings)
    {
        settings.MaxConnectionPoolSize = 50;
        settings.MinConnectionPoolSize = 5;
        settings.MaxConnectionIdleTime = TimeSpan.FromMinutes(10);
        return new MongoClient(settings);
    }

    public static bool IsTransient(Exception e) => e switch
    {
        MongoConnectionException => true,
        // Follows a lost connection until the pool reconnects.
        MongoConnectionPoolPausedException => true,
        MongoCommandException c => TransientCodes.Contains(c.Code),
        _ => false,
    };

    // The driver retries a write once; an election can last longer than that.
    public static async Task<T> WithRetry<T>(Func<Task<T>> op)
    {
        var delay = 0.5;
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return await op();
            }
            catch (Exception e) when (attempt < MaxAttempts && IsTransient(e))
            {
                await Task.Delay(TimeSpan.FromSeconds(delay));
                delay = Math.Min(delay * 2, 8);
            }
        }
    }

    // The caller makes orderKey, so a repeat finds the existing order.
    public static Task<UpdateResult> PlaceOrder(
        IMongoCollection<BsonDocument> orders, string orderKey, string sku) =>
        WithRetry(() => orders.UpdateOneAsync(
            Builders<BsonDocument>.Filter.Eq("_id", orderKey),
            Builders<BsonDocument>.Update
                .SetOnInsert("sku", sku)
                .SetOnInsert("qty", 1),
            new UpdateOptions { IsUpsert = true }));
}
```

For a multi-document change use `session.WithTransactionAsync(...)`, which retries on the transaction error labels by itself.

### 3. Framework: ASP.NET Core with EF Core (MongoDB.EntityFrameworkCore)

**`appsettings.json`**

```json
{
  "Mongo": {
    "Host": "192.0.2.50:27017",
    "Database": "catalog",
    "User": "catalog_app",
    "CaFile": "/etc/myapp/certs/catalog-mongo-ca.crt"
  }
}
```

**`Program.cs`**

```csharp
using Microsoft.EntityFrameworkCore;
using MongoDB.Driver;

var builder = WebApplication.CreateBuilder(args);
var cfg = builder.Configuration.GetSection("Mongo");

var settings = MongoClientSettings.FromConnectionString(
    $"mongodb://{cfg["Host"]}/?directConnection=true" +
    "&tls=true&w=majority&connectTimeoutMS=5000" +
    "&serverSelectionTimeoutMS=15000");
settings.Credential = MongoCredential.CreateCredential("admin", cfg["User"],
    Environment.GetEnvironmentVariable("DB_PASSWORD"));
settings.SslSettings = new SslSettings
{
    ServerCertificateValidationCallback =
        ClusterCa.Validator(cfg["CaFile"]!, checkName: false),
};

var mongo = Orders.CreatePooledClient(settings);
builder.Services.AddSingleton<IMongoClient>(mongo);
builder.Services.AddDbContext<CatalogDb>(
    o => o.UseMongoDB(mongo, cfg["Database"]!));

var app = builder.Build();
app.MapGet("/products/{sku}", async (string sku, CatalogDb db) =>
    await db.Products.FirstOrDefaultAsync(p => p.Sku == sku) is { } product
        ? Results.Ok(product)
        : Results.NotFound());
app.Run();
```

**`CatalogDb.cs`**

```csharp
using Microsoft.EntityFrameworkCore;
using MongoDB.Bson;
using MongoDB.EntityFrameworkCore.Extensions;

public class Product
{
    public ObjectId Id { get; set; }
    public string Sku { get; set; } = "";
    public int Qty { get; set; }
}

public class CatalogDb(DbContextOptions<CatalogDb> options) : DbContext(options)
{
    public DbSet<Product> Products => Set<Product>();

    protected override void OnModelCreating(ModelBuilder model)
    {
        var product = model.Entity<Product>();
        product.ToCollection("products");
        product.Property(p => p.Sku).HasElementName("sku");
        product.Property(p => p.Qty).HasElementName("qty");
    }
}
```

### 4. .NET Framework 4.8 (Web.config, ASP.NET MVC / Web API)

`MongoDB.Driver` 3.x still ships a `net472` build, which .NET Framework 4.8 uses, so the current 3.x line works here and no 2.x driver is needed. EF Core for MongoDB does not run on .NET Framework: use the driver directly.

**`Web.config`**

```xml
<configuration>
  <appSettings>
    <add key="Mongo.Host" value="192.0.2.50:27017" />
    <add key="Mongo.User" value="catalog_app" />
    <add key="Mongo.CaFile" value="C:\myapp\certs\catalog-mongo-ca.crt" />
    <!-- DB_PASSWORD comes from the environment, never from this file -->
  </appSettings>
  <system.web>
    <httpRuntime targetFramework="4.8" />
  </system.web>
</configuration>
```

**`App_Start/Mongo.cs`**

```csharp
using System;
using System.Configuration;
using System.Net.Security;
using System.Security.Cryptography.X509Certificates;
using MongoDB.Driver;

public static class Mongo
{
    // One client for the whole application: it holds the connection pool.
    private static readonly Lazy<MongoClient> Shared =
        new Lazy<MongoClient>(Connect);

    public static MongoClient Client => Shared.Value;

    private static MongoClient Connect()
    {
        var app = ConfigurationManager.AppSettings;
        var password = Environment.GetEnvironmentVariable("DB_PASSWORD")
            ?? throw new InvalidOperationException("DB_PASSWORD is not set");
        var settings = MongoClientSettings.FromConnectionString(
            "mongodb://" + app["Mongo.Host"] +
            "/?directConnection=true" +
            "&tls=true&w=majority&connectTimeoutMS=5000" +
            "&serverSelectionTimeoutMS=15000");
        settings.Credential = MongoCredential.CreateCredential(
            "admin", app["Mongo.User"], password);
        settings.SslSettings = new SslSettings
        {
            ServerCertificateValidationCallback =
                Validator(app["Mongo.CaFile"], checkName: false),
        };
        return new MongoClient(settings);
    }

    // .NET Framework has no CustomTrustStore: build the chain with the CA
    // as an extra certificate, then require the CA as its root.
    private static RemoteCertificateValidationCallback Validator(
        string caPath, bool checkName)
    {
        var ca = new X509Certificate2(caPath);
        return (sender, cert, peerChain, errors) =>
        {
            if (cert == null)
            {
                return false;
            }
            if (checkName &&
                (errors & SslPolicyErrors.RemoteCertificateNameMismatch) != 0)
            {
                return false;
            }
            using (var chain = new X509Chain())
            {
                chain.ChainPolicy.ExtraStore.Add(ca);
                chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
                chain.ChainPolicy.VerificationFlags =
                    X509VerificationFlags.AllowUnknownCertificateAuthority;
                if (!chain.Build(new X509Certificate2(cert)))
                {
                    return false;
                }
                var root = chain.ChainElements[chain.ChainElements.Count - 1];
                return root.Certificate.Thumbprint == ca.Thumbprint;
            }
        };
    }
}
```

A controller reads with `Mongo.Client.GetDatabase("catalog")`; the `WithRetry` helper of tier 2 works unchanged. On .NET Framework 4.8, keep `targetFramework="4.8"` and do not set `ServicePointManager.SecurityProtocol`: Windows then picks TLS 1.2 (or 1.3 where the OS supports it). `X509Certificate2` reads the PEM file of the CA directly, but only its first certificate: during a CA renewal, or on a DR pair, the file holds two CAs, so save each to its own file and accept a root that matches either.

> [!NOTE]
> **Other ways to connect**
>
> Without an HA endpoint, list the members with `?replicaSet=catalog-mongo` instead of `directConnection=true` and pass `checkName: true`, so the host name is checked too: `mongodb://192.0.2.11:27017,192.0.2.12:27017,192.0.2.13:27017/`. The driver then finds the primary and follows elections itself. This works and Stratum's console names it a good choice for drivers that support it; this guide uses the HA endpoint as its one default.

---

[All languages for MongoDB and Percona Server for MongoDB](../README.md) · [All databases](../../README.md) · Never lose the data: it is the main principle of Stratum CC.
