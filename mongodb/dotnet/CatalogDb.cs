using Microsoft.EntityFrameworkCore;
using MongoDB.Bson;
using MongoDB.EntityFrameworkCore.Extensions;

public class Product
{
    public ObjectId Id { get; set; }
    public string Sku { get; set; } = "";
    public int Qty { get; set; }
}

public class CatalogDb(DbContextOptions<CatalogDb> options) : DbContext(options)
{
    public DbSet<Product> Products => Set<Product>();

    protected override void OnModelCreating(ModelBuilder model)
    {
        var product = model.Entity<Product>();
        product.ToCollection("products");
        product.Property(p => p.Sku).HasElementName("sku");
        product.Property(p => p.Qty).HasElementName("qty");
    }
}
