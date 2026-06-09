using BasisBank.ProductCatalog.Api.Entities;

namespace BasisBank.ProductCatalog.Api.DTOs.Responses {
    public record ProductResponse(
        int Id,
        string Name,
        decimal Price,
        int StockQuantity,
        string SKU,
        bool IsActive
    ) {
        public static ProductResponse FromEntity(Product p) =>
             new ProductResponse(
                 p.Id,
                 p.Name,
                 p.Price,
                 p.StockQuantity,
                 p.SKU,
                 p.IsActive
             );
    }
}
