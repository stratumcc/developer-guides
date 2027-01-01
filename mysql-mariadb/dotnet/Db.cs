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
