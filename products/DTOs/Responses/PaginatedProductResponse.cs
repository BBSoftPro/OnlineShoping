namespace BasisBank.ProductCatalog.Api.DTOs.Responses {
    public class PaginatedProductResponse {
        public int TotalCount { get; set; }
        public int Page { get; set; }
        public int PageSize { get; set; }
        public IEnumerable<ProductResponse> Products { get; set; } = new List<ProductResponse>();
    }
}
