using BasisBank.Orders.Api.Entities;
using Microsoft.EntityFrameworkCore;

namespace BasisBank.Orders.Api.Data {
    public class OrdersDbContext : DbContext {
        public OrdersDbContext(DbContextOptions<OrdersDbContext> options) : base(options) { }
        public DbSet<Order> Orders { get; set; }
        public DbSet<OrderItem> OrderItems { get; set; }
        public DbSet<CartItem> CartItems { get; set; }

        protected override void OnModelCreating(ModelBuilder modelBuilder) {
            base.OnModelCreating(modelBuilder);
            modelBuilder.Entity<CartItem>(entity => {
                entity.HasKey(item => item.Id);
                entity.HasIndex(item => new { item.CustomerId, item.ProductId }).IsUnique();
                entity.Property(item => item.UpdatedAt).HasColumnType("datetime2");
            });
        }
    }
}
