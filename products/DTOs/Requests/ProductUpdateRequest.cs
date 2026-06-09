namespace BasisBank.ProductCatalog.Api.DTOs.Requests {
    public class ProductUpdateRequest {
        public int Id { get; set; }
        public string SKU { get; set; } = string.Empty;
        public decimal Price { get; set; }
        public int StockQuantity { get; set; }
        public bool IsActive { get; set; }
    }
}
