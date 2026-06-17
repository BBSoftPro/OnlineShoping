using BasisBank.ProductCatalog.Api.Data;
using BasisBank.ProductCatalog.Api.DTOs.Requests;
using BasisBank.ProductCatalog.Api.DTOs.Responses;
using BasisBank.ProductCatalog.Api.Entities;
using BasisBank.ProductCatalog.Api.Interfaces;
using BasisBank.SharedLib.Exceptions;
using Microsoft.EntityFrameworkCore;

namespace BasisBank.ProductCatalog.Api.Services {
    public class ProductsService : IProductsService {
        private readonly CatalogDbContext _context;

        public ProductsService(CatalogDbContext context, ILogger<ProductsService> logger) {
            _context = context;
        }

        public async Task<PaginatedProductResponse> GetProductsAsync(string? name, int page, int pageSize) {
            page = page <= 0 ? 1 : page;
            pageSize = pageSize <= 0 ? 10 : pageSize;

            var query = _context.Products.AsQueryable().Where(p => p.IsActive);

            if (!string.IsNullOrEmpty(name)) {
                query = query.Where(p => p.Name.Contains(name));
            }

            var totalCount = await query.CountAsync();

            var products = await query
                .OrderBy(p => p.Id)
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .ToListAsync();

            return new PaginatedProductResponse {
                TotalCount = totalCount,
                Page = page,
                PageSize = pageSize,
                Products = products.Select(ProductResponse.FromEntity).ToList()
            };
        }

        public async Task<ProductResponse> GetProductByIdAsync(int id) {
            var product = await _context.Products.FindAsync(id);
            if (product == null)
                throw new ApiException(ApiErrorCode.ProductNotFound, $"Product Not Found With ID: {id}");

            return ProductResponse.FromEntity(product);
        }

        public async Task<ProductResponse> CreateProductAsync(ProductCreateRequest request) {

            var pod = await _context.Products
                .Where(p => p.SKU == request.SKU || p.Name == request.Name)
                .Select(p => new { p.Name, p.SKU })
                .ToListAsync();

            if (pod.Any()) {
                if (pod.Any(d => d.Name == request.Name)) {
                    throw new ApiException(ApiErrorCode.ProductAlreadyRegistered, $"The Product '{request.Name}' is already Registried");
                }

                if (pod.Any(d => d.SKU == request.SKU)) {
                    throw new ApiException(ApiErrorCode.ProductAlreadyRegistered, $"The Product '{request.SKU}' is already Registried");
                }
            }

            var product = new Product {
                Name = request.Name,
                SKU = request.SKU,
                Price = request.Price,
                StockQuantity = request.StockQuantity,
                IsActive = true
            };

            _context.Products.Add(product);
            await _context.SaveChangesAsync();

            return ProductResponse.FromEntity(product);
        }

        public async Task UpdateProductAsync(int id, ProductUpdateRequest request) {
            if (id != request.Id)
                throw new ApiException(ApiErrorCode.BadRequest, "BadRequest");

            var existingProduct = await _context.Products.FindAsync(id);
            if (existingProduct == null)
                throw new ApiException(ApiErrorCode.ProductNotFound, $"Product Not Found With ID: {id}");

            var skuExists = await _context.Products.AnyAsync(p => p.SKU == request.SKU && p.Id != id);
            if (skuExists)
                    throw new ApiException(ApiErrorCode.ProductAlreadyRegistered, $"The Product '{request.SKU}' is already Registried");

            existingProduct.SKU = request.SKU;
            existingProduct.Price = request.Price;
            existingProduct.StockQuantity = request.StockQuantity;
            existingProduct.IsActive = request.IsActive;

            await _context.SaveChangesAsync();
        }

        public async Task<List<ProductCheckResponse>> CheckStockBulkAsync(List<ProductCheckRequest> requestedItems) {
            var productIds = requestedItems.Select(x => x.ProductId).ToList();

            var products = await _context.Products
                .Where(p => productIds.Contains(p.Id) && p.IsActive)
                .Select(p => new { p.Id, p.Price, p.StockQuantity })
                .ToListAsync();

            return products
                .Select(p => {
                    var requestedQty = requestedItems.First(ri => ri.ProductId == p.Id).Quantity;
                    bool isAvailable = p.StockQuantity >= requestedQty;
                    return new ProductCheckResponse(p.Id, isAvailable, p.Price, isAvailable ? "OK" : "Insufficient stock");
                })
                .ToList();
        }

        public async Task<object> IncreaseStockAsync(int id, int quantity) {
            if (quantity <= 0)
                throw new ApiException(ApiErrorCode.BadRequest, "BadRequest");

            var product = await _context.Products.FindAsync(id);
            if (product == null)
                throw new ApiException(ApiErrorCode.ProductNotFound, $"Product Not Found With ID: {id}");

            product.StockQuantity += quantity;

            if (product.StockQuantity > 0 && !product.IsActive) {
                product.IsActive = true;
            }

            await _context.SaveChangesAsync();

            return new { message = "მარაგი განახლდა", remainingStock = product.StockQuantity };
        }

        public async Task<object> DecreaseStockAsync(int id, int quantity) {
            if (quantity <= 0)
                throw new ApiException(ApiErrorCode.BadRequest, "BadRequest");

            var affectedRows = await _context.Database.ExecuteSqlRawAsync(
                "UPDATE Products SET StockQuantity = StockQuantity - {0} WHERE Id = {1} AND IsActive = 1 AND StockQuantity >= {0}",
                quantity, id);

            if (affectedRows == 0) {
                var prod = await _context.Products.FindAsync(id);
                if (prod == null || !prod.IsActive)
                    throw new ApiException(ApiErrorCode.ProductNotFound, $"Product Not Found With ID: {id}");
            }

            var updatedProduct = await _context.Products.FindAsync(id);

            if (updatedProduct!.StockQuantity == 0) {
                updatedProduct.IsActive = false;
                await _context.SaveChangesAsync();
            }

            return new {
                message = "Stock has been updated",
                remainingStock = updatedProduct.StockQuantity,
                status = updatedProduct.IsActive ? "Active" : "Deactivated"
            };
        }
    }
}