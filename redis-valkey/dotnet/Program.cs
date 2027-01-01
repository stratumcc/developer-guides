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
