using BasisBank.ProductCatalog.Api.Entities;
using Microsoft.EntityFrameworkCore;

namespace BasisBank.ProductCatalog.Api.Data {
    public class CatalogDbContext : DbContext {
        public CatalogDbContext(DbContextOptions<CatalogDbContext> options) : base(options) {
        }

        // ეს DbSet შექმნის Products ცხრილს მონაცემთა ბაზაში
        public DbSet<Product> Products { get; set; }

        protected override void OnModelCreating(ModelBuilder modelBuilder) {
            modelBuilder.Entity<Product>()
                        .Property(p => p.Price)
                        .HasColumnType("decimal(18,2)");
        }
    }
}
