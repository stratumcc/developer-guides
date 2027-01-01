using MongoDB.Bson;
using MongoDB.Driver;

const string Host = "192.0.2.50:27017"; // HA endpoint
const string CaFile = "/etc/myapp/certs/catalog-mongo-ca.crt";

var password = Environment.GetEnvironmentVariable("DB_PASSWORD")
    ?? throw new InvalidOperationException("DB_PASSWORD is not set");

var settings = MongoClientSettings.FromConnectionString(
    $"mongodb://{Host}/?directConnection=true&tls=true&w=majority" +
    "&connectTimeoutMS=5000&serverSelectionTimeoutMS=15000");
settings.Credential =
    MongoCredential.CreateCredential("admin", "catalog_app", password);
settings.SslSettings = new SslSettings
{
    ServerCertificateValidationCallback =
        ClusterCa.Validator(CaFile, checkName: false),
};

try
{
    using var client = new MongoClient(settings);
    var products = client.GetDatabase("catalog")
        .GetCollection<BsonDocument>("products");
    var product = await products
        .Find(new BsonDocument("sku", "A-100"))
        .FirstOrDefaultAsync();
    Console.WriteLine(product?.ToJson() ?? "not found");
    return 0;
}
catch (Exception e) when (e is MongoException or TimeoutException)
{
    Console.Error.WriteLine($"MongoDB error: {e.Message}");
    return 1;
}
