using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Npgsql;

public static class Db
{
    private const int MaxAttempts = 5;

    private static readonly HashSet<string> TransientCodes =
        new HashSet<string>
        {
            "57P01", "57P02", "57P03", "25006", "40001", "40P01",
        };

    public static bool IsTransient(Exception e)
    {
        if (e is PostgresException pg)
        {
            return pg.SqlState.StartsWith("08", StringComparison.Ordinal)
                || TransientCodes.Contains(pg.SqlState);
        }
        return e is NpgsqlException npgsql && npgsql.IsTransient;
    }

    public static async Task<T> WithRetry<T>(
        NpgsqlDataSource dataSource, Func<NpgsqlConnection, Task<T>> work)
    {
        var delay = TimeSpan.FromMilliseconds(500);
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                using (var conn = await dataSource.OpenConnectionAsync())
                using (var tx = conn.BeginTransaction())
                {
                    var result = await work(conn);
                    await tx.CommitAsync();
                    return result;
                }
            }
            catch (Exception e) when (attempt < MaxAttempts && IsTransient(e))
            {
                await Task.Delay(delay);
                delay = TimeSpan.FromSeconds(
                    Math.Min(delay.TotalSeconds * 2, 8));
            }
        }
    }
}
