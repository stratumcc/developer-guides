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
