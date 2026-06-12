using BasisBank.ProductCatalog.Api.DTOs.Requests;
using BasisBank.ProductCatalog.Api.DTOs.Responses;

namespace BasisBank.ProductCatalog.Api.Interfaces {
    public interface IProductsService {
        Task<PaginatedProductResponse> GetProductsAsync(string? name, int page, int pageSize);
        Task<ProductResponse> GetProductByIdAsync(int id);
        Task<ProductResponse> CreateProductAsync(ProductCreateRequest request);
        Task UpdateProductAsync(int id, ProductUpdateRequest request);
        Task<List<ProductCheckResponse>> CheckStockBulkAsync(List<ProductCheckRequest> requestedItems);
        Task<object> IncreaseStockAsync(int id, int quantity);
        Task<object> DecreaseStockAsync(int id, int quantity);
    }
}