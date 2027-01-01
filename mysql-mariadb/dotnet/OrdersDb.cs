using System;
using System.Collections.Generic;
using System.Configuration;
using System.Diagnostics;
using System.IO;
using System.Threading;
using MySqlConnector;

public static class OrdersDb
{
    private const int MaxAttempts = 5;
    private static readonly TimeSpan MaxDelay = TimeSpan.FromSeconds(8);
    private static readonly HashSet<int> TransientCodes =
        new HashSet<int> { 1213, 1205, 1047, 1290, 2006, 2013 };
    private static readonly string ConnectionString = Build();

    private static string Build()
    {
        var builder = new MySqlConnectionStringBuilder(ConfigurationManager
            .ConnectionStrings["Orders"].ConnectionString);
        builder.Password = Environment.GetEnvironmentVariable("DB_PASSWORD")
            ?? throw new InvalidOperationException("DB_PASSWORD is not set");
        return builder.ConnectionString;
    }

    private static bool IsTransient(MySqlException ex)
    {
        return ex.IsTransient
            || TransientCodes.Contains(ex.Number)
            || ex.InnerException is IOException;
    }

    // The tier 2 helper in C# 7.3 form.
    public static T WithRetry<T>(
        Func<MySqlConnection, MySqlTransaction, T> work)
    {
        var delay = TimeSpan.FromMilliseconds(500);
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                using (var conn = new MySqlConnection(ConnectionString))
                {
                    conn.Open();
                    using (var tx = conn.BeginTransaction())
                    {
                        var result = work(conn, tx);
                        tx.Commit();
                        return result;
                    }
                }
            }
            catch (MySqlException ex) when (attempt < MaxAttempts
                && IsTransient(ex))
            {
                Thread.Sleep(delay);
                delay = TimeSpan.FromTicks(
                    Math.Min(delay.Ticks * 2, MaxDelay.Ticks));
            }
        }
    }

    // request_id is unique: 1062 means an earlier attempt stored it.
    public static void PlaceOrder(string requestId, string item)
    {
        try
        {
            WithRetry((conn, tx) =>
            {
                using (var cmd = new MySqlCommand(
                    "INSERT INTO orders (request_id, item) VALUES (@r, @i)",
                    conn, tx))
                {
                    cmd.Parameters.AddWithValue("@r", requestId);
                    cmd.Parameters.AddWithValue("@i", item);
                    return cmd.ExecuteNonQuery();
                }
            });
        }
        catch (MySqlException ex) when (ex.Number == 1062)
        {
            Trace.TraceInformation("Order {0} already stored", requestId);
        }
    }
}
