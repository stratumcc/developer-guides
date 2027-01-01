using Microsoft.EntityFrameworkCore;
using Npgsql;

var builder = WebApplication.CreateBuilder(args);
var settings = builder.Configuration.GetSection("Billing");

var connectionString = new NpgsqlConnectionStringBuilder
{
    Host = settings["Host"],
    Port = 5432,
    Database = settings["Database"],
    Username = settings["Username"],
    Password = Environment.GetEnvironmentVariable("DB_PASSWORD"),
    SslMode = SslMode.VerifyCA,
    RootCertificate = settings["RootCertificate"],
    Timeout = 5,
    ConnectionLifetime = 300, // pooled connections live at most five minutes
}.ConnectionString;

builder.Services.AddDbContext<BillingContext>(options =>
    options.UseNpgsql(connectionString, npgsql => npgsql.EnableRetryOnFailure(
        maxRetryCount: 4,
        maxRetryDelay: TimeSpan.FromSeconds(8),
        errorCodesToAdd: ["25006", "57P01", "57P02"])));

var app = builder.Build();

app.MapPost("/payments", async (NewPayment payment, BillingContext db) =>
{
    await db.Database.ExecuteSqlAsync($"""
        INSERT INTO payments (idempotency_key, amount)
        VALUES ({payment.Key}, {payment.Amount})
        ON CONFLICT (idempotency_key) DO NOTHING
        """);
    return Results.StatusCode(StatusCodes.Status201Created);
});

app.Run();

public record NewPayment(string Key, long Amount);

public class BillingContext(DbContextOptions<BillingContext> options)
    : DbContext(options);
