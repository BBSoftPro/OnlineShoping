using BasisBank.Orders.Api.Entities;
using Microsoft.EntityFrameworkCore;

namespace BasisBank.Orders.Api.Data {
    public class OrdersDbContext : DbContext {
        // კონსტრუქტორი, რომელიც ბაზასთან კავშირს ამყარებს
        public OrdersDbContext(DbContextOptions<OrdersDbContext> options) : base(options) { }

        // ჩვენი ცხრილები ბაზაში
        public DbSet<Order> Orders { get; set; }
        public DbSet<OrderItem> OrderItems { get; set; }
    }
}
