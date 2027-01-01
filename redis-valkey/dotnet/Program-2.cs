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
