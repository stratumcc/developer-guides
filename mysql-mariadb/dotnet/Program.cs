using MySqlConnector;

const string CaFile = "/etc/myapp/certs/orders-galera-ca.crt";

var builder = new MySqlConnectionStringBuilder
{
    Server = "192.0.2.50",
    Port = 3306,
    Database = "orders",
    UserID = "orders_app",
    Password = Environment.GetEnvironmentVariable("DB_PASSWORD"),
    // The HA address is not in the node certificates: chain check only.
    SslMode = MySqlSslMode.VerifyCA,
    SslCa = CaFile,
    ConnectionTimeout = 5, // seconds
    DefaultCommandTimeout = 30,
};

try
{
    await using var conn = new MySqlConnection(builder.ConnectionString);
    await conn.OpenAsync();
    await using var cmd = new MySqlCommand("SELECT @@hostname", conn);
    Console.WriteLine($"Connected to {await cmd.ExecuteScalarAsync()}");
    return 0;
}
catch (MySqlException ex)
{
    Console.Error.WriteLine($"Database error {ex.Number}: {ex.Message}");
    return 1;
}
