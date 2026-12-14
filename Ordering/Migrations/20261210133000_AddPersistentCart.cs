using BasisBank.Orders.Api.Data;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BasisBank.Orders.Api.Migrations {
    [DbContext(typeof(OrdersDbContext))]
    [Migration("20261210133000_AddPersistentCart")]
    public partial class AddPersistentCart : Migration {
        protected override void Up(MigrationBuilder migrationBuilder) {
            migrationBuilder.CreateTable(
                name: "CartItems",
                columns: table => new {
                    Id = table.Column<int>(type: "int", nullable: false).Annotation("SqlServer:Identity", "1, 1"),
                    CustomerId = table.Column<int>(type: "int", nullable: false),
                    ProductId = table.Column<int>(type: "int", nullable: false),
                    Quantity = table.Column<int>(type: "int", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table => table.PrimaryKey("PK_CartItems", x => x.Id));

            migrationBuilder.CreateIndex("IX_CartItems_CustomerId_ProductId", "CartItems", new[] { "CustomerId", "ProductId" }, unique: true);
        }

        protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.DropTable(name: "CartItems");
    }
}
