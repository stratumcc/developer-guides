# Redis and Valkey: C# C# and .NET StackExchange.Redis, ASP.NET Core, .NET Framework 4.8

From the [Stratum CC Developer Guide: Redis and Valkey](https://stratumcc.com/assets/docs/stratum-cc-developer-guide-redis-valkey.pdf) (chapter 3). Every file in this folder was run against a real Stratum CC cluster through its HA endpoint. Addresses are documentation examples (192.0.2.x); passwords come from the environment.


Use StackExchange.Redis 2.6 or later on .NET 8 or later. `TrustIssuer` checks the host name too, so the HA address needs a `CertificateValidation` callback that checks the chain against the cluster CA and accepts only a name mismatch. One small class holds it for every tier.

### 1. Core driver (StackExchange.Redis)

**`ClusterCa.cs`**

```csharp
using System.Net.Security;
using System.Security.Cryptography.X509Certificates;
using StackExchange.Redis;

public static class ClusterCa
{
    // Node certificates do not name the HA address: check the chain
    // against the cluster CA and accept only a host name mismatch.
    public static void Trust(ConfigurationOptions options, string caFile)
    {
        var roots = new X509Certificate2Collection();
        roots.ImportFromPemFile(caFile);
        options.CertificateValidation += (_, cert, _, errors) =>
        {
            const SslPolicyErrors allowed =
                SslPolicyErrors.RemoteCertificateNameMismatch
                | SslPolicyErrors.RemoteCertificateChainErrors;
            if (cert is null || (errors & ~allowed) != 0)
            {
                return false;
            }
            using var chain = new X509Chain();
            chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
            chain.ChainPolicy.CustomTrustStore.AddRange(roots);
            chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
            return chain.Build(new X509Certificate2(cert));
        };
    }
}
```

**`Program.cs`**

```csharp
using StackExchange.Redis;

const string CaFile = "/etc/myapp/certs/session-cache-ca.crt";

var options = new ConfigurationOptions
{
    EndPoints = { { "192.0.2.50", 6379 } }, // HA endpoint
    Password = Environment.GetEnvironmentVariable("REDIS_PASSWORD"),
    Ssl = true,
    ConnectTimeout = 3000,
    SyncTimeout = 3000,
    AbortOnConnectFail = false, // keep trying in the background
};
ClusterCa.Trust(options, CaFile);

try
{
    // Create once and share: the multiplexer reconnects by itself.
    await using var redis = await ConnectionMultiplexer.ConnectAsync(options);
    var db = redis.GetDatabase();
    await db.StringSetAsync("greeting", "hello");
    Console.WriteLine(await db.StringGetAsync("greeting"));
}
catch (Exception ex) when (ex is RedisException or TimeoutException)
{
    Console.Error.WriteLine($"Redis error: {ex.Message}");
    return 1;
}
return 0;
```

### 2. Retries and idempotent writes (RedisRetry)

**`RedisRetry.cs`**

```csharp
using StackExchange.Redis;

public static class RedisRetry
{
    private const int MaxAttempts = 5;
    private static readonly string[] TransientReplies =
        ["READONLY", "LOADING", "MASTERDOWN"];

    public static bool IsTransient(Exception ex) => ex switch
    {
        RedisConnectionException or RedisTimeoutException => true,
        RedisServerException server => TransientReplies.Any(
            code => server.Message.StartsWith(code, StringComparison.Ordinal)),
        _ => false,
    };

    public static async Task<T> WithRetryAsync<T>(Func<Task<T>> command)
    {
        var delay = TimeSpan.FromMilliseconds(500);
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return await command();
            }
            catch (Exception ex) when (IsTransient(ex) && attempt < MaxAttempts)
            {
                await Task.Delay(delay);
                var next = Math.Min(delay.TotalSeconds * 2, 8);
                delay = TimeSpan.FromSeconds(next);
            }
        }
    }

    // True the first time a request ID is seen, false on a repeat.
    public static async Task<bool> RecordOnceAsync(IDatabase db, string id)
    {
        var first = await WithRetryAsync(() => db.StringSetAsync(
            $"req:{id}", "done", TimeSpan.FromDays(1), When.NotExists));
        // Replication is asynchronous: wait up to 1 s for one replica.
        var replicas = (long)await db.ExecuteAsync("WAIT", 1, 1000);
        if (replicas < 1)
        {
            Console.Error.WriteLine($"req:{id} is not on a replica yet");
        }
        return first;
    }
}
```

A non-transient error, or the last failed attempt, leaves the `catch` filter false, so the original exception reaches the caller unchanged.

### 3. Framework: ASP.NET Core (IDistributedCache (Microsoft.Extensions.Caching.StackExchangeRedis))

EF Core has no Redis provider; Redis serves ASP.NET Core as the distributed cache and session store.

**`appsettings.json`**

```json
{
  "Redis": {
    "Host": "192.0.2.50",
    "Port": 6379,
    "CaFile": "/etc/myapp/certs/session-cache-ca.crt"
  }
}
```

**`Program.cs`**

```csharp
using Microsoft.Extensions.Caching.Distributed;
using StackExchange.Redis;

var builder = WebApplication.CreateBuilder(args);
var redis = builder.Configuration.GetSection("Redis");

var options = new ConfigurationOptions
{
    EndPoints = { { redis["Host"]!, redis.GetValue<int>("Port") } },
    Password = Environment.GetEnvironmentVariable("REDIS_PASSWORD"),
    Ssl = true,
    ConnectTimeout = 3000,
    AbortOnConnectFail = false,
};
ClusterCa.Trust(options, redis["CaFile"]!);

builder.Services.AddStackExchangeRedisCache(cache =>
{
    cache.ConfigurationOptions = options;
    cache.InstanceName = "myapp:";
});
builder.Services.AddSession(); // sessions use the same cache

var app = builder.Build();
app.UseSession();
app.MapGet("/hello", async (IDistributedCache cache) =>
    await cache.GetStringAsync("greeting") ?? "not cached");
app.Run();
```

### 4. .NET Framework 4.8 (Web.config, ASP.NET MVC / Web API)

StackExchange.Redis ships builds for .NET Framework 4.6.1 and 4.7.2 (used by 4.8) with the same options. What differs: settings come from `Web.config` through `ConfigurationManager`, a static `Lazy<T>` holds the one shared connection, the language is C# 7.3, and `X509Chain` has no custom root store, so the callback compares the root of the chain with the cluster CA itself.

**`Web.config`**

```xml
<configuration>
  <appSettings>
    <add key="Redis:Host" value="192.0.2.50" />
    <add key="Redis:CaFile" value="C:\myapp\certs\session-cache-ca.crt" />
    <!-- No password here: the application reads REDIS_PASSWORD
         from the environment of the application pool. -->
  </appSettings>
</configuration>
```

**`RedisConnection.cs`**

```csharp
using System;
using System.Configuration;
using System.Linq;
using System.Net.Security;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using System.Web.Http;
using StackExchange.Redis;

public static class RedisConnection
{
    // One multiplexer for the whole application, created on first use.
    private static readonly Lazy<ConnectionMultiplexer> Shared =
        new Lazy<ConnectionMultiplexer>(Connect);

    public static ConnectionMultiplexer Instance => Shared.Value;

    private static ConnectionMultiplexer Connect()
    {
        var settings = ConfigurationManager.AppSettings;
        var options = new ConfigurationOptions
        {
            Password = Environment.GetEnvironmentVariable("REDIS_PASSWORD"),
            Ssl = true,
            SslProtocols = SslProtocols.Tls12,
            ConnectTimeout = 3000,
            SyncTimeout = 3000,
            AbortOnConnectFail = false, // so Lazy never caches a failure
        };
        options.EndPoints.Add(settings["Redis:Host"], 6379); // HA endpoint
        var ca = new X509Certificate2(settings["Redis:CaFile"]);
        options.CertificateValidation +=
            (sender, cert, chain, errors) => IsFromClusterCa(cert, errors, ca);
        return ConnectionMultiplexer.Connect(options);
    }

    // Accepts the certificate only if its chain ends at the cluster CA.
    // The HA address is not in the node certificates, so a name mismatch
    // is allowed.
    private static bool IsFromClusterCa(
        X509Certificate cert, SslPolicyErrors errors, X509Certificate2 ca)
    {
        const SslPolicyErrors allowed =
            SslPolicyErrors.RemoteCertificateNameMismatch
            | SslPolicyErrors.RemoteCertificateChainErrors;
        if (cert == null || (errors & ~allowed) != 0)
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
            return root.Certificate.Thumbprint == ca.Thumbprint
                && chain.ChainStatus.All(s =>
                    s.Status == X509ChainStatusFlags.NoError
                    || s.Status == X509ChainStatusFlags.UntrustedRoot);
        }
    }
}

public class VisitsController : ApiController
{
    public long Get()
    {
        return RedisConnection.Instance.GetDatabase().StringIncrement("visits");
    }
}
```

On .NET Framework, do not set `ServicePointManager.ServerCertificateValidationCallback` for Redis: it applies to the whole process and does not reach StackExchange.Redis connections. The `RedisRetry` helper of tier 2 works in C# 7.3 if its collection expression is written as `new[] { ... }` and its `switch` expression as `if` statements. Dispose the multiplexer in `Application_End` of `Global.asax` if the pool recycles often.

> [!NOTE]
> **Other ways to connect**
>
> Without an HA endpoint, list the three Sentinels (port 26379) in `EndPoints` and set `ServiceName = "stratum"`: the multiplexer asks them for the master, and `TrustIssuer(caFile)` with the host name check on is enough there.

---

[All languages for Redis and Valkey](../README.md) · [All databases](../../README.md) · Never lose the data: it is the main principle of Stratum CC.
