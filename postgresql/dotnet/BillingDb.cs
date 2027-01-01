using System;
using System.Configuration;
using System.Threading.Tasks;
using Npgsql;

public static class BillingDb
{
    // One data source for the whole application: it owns the pool.
    private static readonly NpgsqlDataSource DataSource = Create();

    private static NpgsqlDataSource Create()
    {
        var configured = ConfigurationManager.ConnectionStrings["Billing"];
        var builder = new NpgsqlConnectionStringBuilder(
            configured.ConnectionString)
        {
            Password = Environment.GetEnvironmentVariable("DB_PASSWORD"),
        };
        return NpgsqlDataSource.Create(builder.ConnectionString);
    }

    public static Task<int> RecordPaymentAsync(string key, long amount)
    {
        return Db.WithRetry(DataSource, async conn =>
        {
            using (var cmd = new NpgsqlCommand(
                "INSERT INTO payments (idempotency_key, amount) " +
                "VALUES (@key, @amount) " +
                "ON CONFLICT (idempotency_key) DO NOTHING", conn))
            {
                cmd.Parameters.AddWithValue("key", key);
                cmd.Parameters.AddWithValue("amount", amount);
                return await cmd.ExecuteNonQueryAsync();
            }
        });
    }
}
