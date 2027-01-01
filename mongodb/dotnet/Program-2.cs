using Microsoft.EntityFrameworkCore;
using MongoDB.Driver;

var builder = WebApplication.CreateBuilder(args);
var cfg = builder.Configuration.GetSection("Mongo");

var settings = MongoClientSettings.FromConnectionString(
    $"mongodb://{cfg["Host"]}/?directConnection=true" +
    "&tls=true&w=majority&connectTimeoutMS=5000" +
    "&serverSelectionTimeoutMS=15000");
settings.Credential = MongoCredential.CreateCredential("admin", cfg["User"],
    Environment.GetEnvironmentVariable("DB_PASSWORD"));
settings.SslSettings = new SslSettings
{
    ServerCertificateValidationCallback =
        ClusterCa.Validator(cfg["CaFile"]!, checkName: false),
};

var mongo = Orders.CreatePooledClient(settings);
builder.Services.AddSingleton<IMongoClient>(mongo);
builder.Services.AddDbContext<CatalogDb>(
    o => o.UseMongoDB(mongo, cfg["Database"]!));

var app = builder.Build();
app.MapGet("/products/{sku}", async (string sku, CatalogDb db) =>
    await db.Products.FirstOrDefaultAsync(p => p.Sku == sku) is { } product
        ? Results.Ok(product)
        : Results.NotFound());
app.Run();
