using Microsoft.EntityFrameworkCore;
using MySqlConnector;

var builder = WebApplication.CreateBuilder(args);
var settings = builder.Configuration.GetSection("Orders");
var connectionString = new MySqlConnectionStringBuilder
{
    Server = settings["Server"],
    Port = 3306,
    Database = settings["Database"],
    UserID = settings["UserID"],
    Password = Environment.GetEnvironmentVariable("DB_PASSWORD"),
    SslMode = MySqlSslMode.VerifyCA,
    SslCa = settings["SslCa"],
    ConnectionTimeout = 5,
    ConnectionLifeTime = 600,
}.ConnectionString;

builder.Services.AddDbContext<OrdersDb>(options => options.UseMySql(
    connectionString,
    ServerVersion.Parse("8.4.0-mysql"), // or "11.4.0-mariadb"
    mysql => mysql.EnableRetryOnFailure(
        maxRetryCount: 5,
        maxRetryDelay: TimeSpan.FromSeconds(8),
        errorNumbersToAdd: [1047, 1290])));

var app = builder.Build();
app.MapGet("/orders/{id:long}", async (long id, OrdersDb db) =>
    await db.Orders.FindAsync(id) is { } order
        ? Results.Ok(order)
        : Results.NotFound());
app.Run();
