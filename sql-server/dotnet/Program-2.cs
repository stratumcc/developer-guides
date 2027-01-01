using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

var csb = new SqlConnectionStringBuilder(
    builder.Configuration.GetConnectionString("Erp"))
{
    Password = Environment.GetEnvironmentVariable("DB_PASSWORD"),
    Encrypt = SqlConnectionEncryptOption.Strict,
    TrustServerCertificate = false,
    ConnectTimeout = 5,
    ConnectRetryCount = 3,
};

builder.Services.AddDbContext<ErpContext>(options =>
    options.UseSqlServer(csb.ConnectionString, sql =>
        sql.EnableRetryOnFailure(
            maxRetryCount: 4,
            maxRetryDelay: TimeSpan.FromSeconds(8),
            errorNumbersToAdd: [596, 976, 978, 983, 3906])));

var app = builder.Build();

app.MapPost("/orders", async (ErpContext db, Order order) =>
{
    var strategy = db.Database.CreateExecutionStrategy();
    await strategy.ExecuteAsync(async () =>
    {
        // OrderKey has a unique index: a repeated request inserts nothing.
        if (!await db.Orders.AnyAsync(o => o.OrderKey == order.OrderKey))
        {
            db.Orders.Add(order);
            await db.SaveChangesAsync();
        }
    });
    return Results.Created($"/orders/{order.OrderKey}", order);
});

app.Run();

public class Order
{
    public int Id { get; set; }
    [Column("order_key")]
    public Guid OrderKey { get; set; }
    public decimal Total { get; set; }
}

public class ErpContext(DbContextOptions<ErpContext> options)
    : DbContext(options)
{
    public DbSet<Order> Orders => Set<Order>();
}
