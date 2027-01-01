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
