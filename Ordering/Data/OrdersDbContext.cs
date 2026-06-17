using BasisBank.Orders.Api.Entities;
using Microsoft.EntityFrameworkCore;

namespace BasisBank.Orders.Api.Data {
    public class OrdersDbContext : DbContext {
        public OrdersDbContext(DbContextOptions<OrdersDbContext> options) : base(options) { }
        public DbSet<Order> Orders { get; set; }
        public DbSet<OrderItem> OrderItems { get; set; }
    }
}
