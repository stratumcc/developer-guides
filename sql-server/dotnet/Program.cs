using System.Data;
using Microsoft.Data.SqlClient;

const string HaAddress = "tcp:192.0.2.50,1433"; // Stratum HA address

var csb = new SqlConnectionStringBuilder
{
    DataSource = HaAddress,
    InitialCatalog = "erp",
    UserID = "erp_app",
    Password = Environment.GetEnvironmentVariable("DB_PASSWORD")
        ?? throw new InvalidOperationException("DB_PASSWORD is not set"),
    Encrypt = SqlConnectionEncryptOption.Strict,
    TrustServerCertificate = false,
    ConnectTimeout = 5,
    ApplicationName = "erp-api",
};

try
{
    await using var conn = new SqlConnection(csb.ConnectionString);
    await conn.OpenAsync();
    await using var cmd = new SqlCommand(
        "SELECT name FROM dbo.customers WHERE id = @id", conn);
    cmd.Parameters.Add("@id", SqlDbType.Int).Value = 42;
    var name = await cmd.ExecuteScalarAsync() as string;
    Console.WriteLine(name ?? "not found");
    return 0;
}
catch (SqlException ex)
{
    Console.Error.WriteLine($"query failed: {ex.Message}");
    return 1;
}
