using System;
using System.ComponentModel.DataAnnotations.Schema;
using System.Configuration;
using System.Data.Entity;
using System.Data.Entity.SqlServer;
using System.Linq;
using Microsoft.Data.SqlClient;

public class Order
{
    public int Id { get; set; }
    [Column("order_key")]
    public Guid OrderKey { get; set; }
    public decimal Total { get; set; }
}

public class ErpDbConfiguration : MicrosoftSqlDbConfiguration
{
    public ErpDbConfiguration()
    {
        SetExecutionStrategy(
            MicrosoftSqlProviderServices.ProviderInvariantName,
            () => new ErpExecutionStrategy());
    }
}

// 5 attempts, at most 8 s apart, plus the availability group role errors.
public class ErpExecutionStrategy : MicrosoftSqlAzureExecutionStrategy
{
    private static readonly int[] RoleErrors = { 596, 976, 978, 983, 3906 };

    public ErpExecutionStrategy() : base(4, TimeSpan.FromSeconds(8)) { }

    protected override bool ShouldRetryOn(Exception ex) =>
        base.ShouldRetryOn(ex)
        || (ex is SqlException sql && RoleErrors.Contains(sql.Number));
}

[DbConfigurationType(typeof(ErpDbConfiguration))]
public class ErpContext : DbContext
{
    public ErpContext()
        : base(new SqlConnection(ConnectionString()), true) { }

    public DbSet<Order> Orders { get; set; }

    private static string ConnectionString()
    {
        var csb = new SqlConnectionStringBuilder(
            ConfigurationManager.ConnectionStrings["Erp"].ConnectionString);
        csb.Password = Environment.GetEnvironmentVariable("DB_PASSWORD");
        return csb.ConnectionString;
    }
}
