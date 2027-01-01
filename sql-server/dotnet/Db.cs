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
