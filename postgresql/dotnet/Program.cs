using Npgsql;

const string CaFile = "/etc/myapp/certs/billing-pg-ca.crt";

var connectionString = new NpgsqlConnectionStringBuilder
{
    Host = "192.0.2.50", // HA endpoint
    Port = 5432,
    Database = "billing",
    Username = "billing_app",
    Password = Environment.GetEnvironmentVariable("DB_PASSWORD"),
    SslMode = SslMode.VerifyCA, // the certificate names the node only
    RootCertificate = CaFile,
    Timeout = 5, // connect timeout in seconds
}.ConnectionString;

try
{
    await using var dataSource = NpgsqlDataSource.Create(connectionString);
    await using var cmd = dataSource.CreateCommand(
        "SELECT host(inet_server_addr()), pg_is_in_recovery()");
    await using var reader = await cmd.ExecuteReaderAsync();
    await reader.ReadAsync();
    var node = reader.GetString(0);
    var standby = reader.GetBoolean(1);
    Console.WriteLine($"Connected to {node} (standby: {standby})");
}
catch (NpgsqlException e)
{
    Console.Error.WriteLine($"Connection failed: {e.Message}");
    return 1;
}

return 0;
