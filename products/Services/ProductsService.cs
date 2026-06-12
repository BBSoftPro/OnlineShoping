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
        private readonly ILogger<ProductsService> _logger;

        public ProductsService(CatalogDbContext context, ILogger<ProductsService> logger) {
            _context = context;
            _logger = logger;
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
                throw new ApiException(ApiErrorCode.NotFound, $"პროდუქტი ID-ით {id} ვერ მოიძებნა", 400);

            return ProductResponse.FromEntity(product);
        }

        public async Task<ProductResponse> CreateProductAsync(ProductCreateRequest request) {

            var pod = await _context.Products
                .Where(p => p.SKU == request.SKU || p.Name == request.Name)
                .Select(p => new { p.Name, p.SKU })
                .ToListAsync();

            if (pod.Any()) {
                if (pod.Any(d => d.Name == request.Name)) {
                    throw new ApiException(ApiErrorCode.Conflict, $"პროდუქტი დასახელებით '{request.Name}' უკვე არსებობს კატალოგში", 69);
                }

                if (pod.Any(d => d.SKU == request.SKU)) {
                    throw new ApiException(ApiErrorCode.Conflict, $"პროდუქტი SKU-თი '{request.SKU}' უკვე არსებობს", 69);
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
                throw new ApiException(ApiErrorCode.BadRequest, "ID-ები არ ემთხვევა", 400);

            var existingProduct = await _context.Products.FindAsync(id);
            if (existingProduct == null)
                throw new ApiException(ApiErrorCode.NotFound, $"პროდუქტი ID-ით {id} ვერ მოიძებნა", 404);

            var skuExists = await _context.Products.AnyAsync(p => p.SKU == request.SKU && p.Id != id);
            if (skuExists)
                throw new ApiException(ApiErrorCode.Conflict, "ეს SKU უკვე გამოყენებულია სხვა პროდუქტის მიერ", 69);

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
                    return new ProductCheckResponse(p.Id, isAvailable, p.Price, isAvailable ? "OK" : "არასაკმარისი მარაგი");
                })
                .ToList();
        }

        public async Task<object> IncreaseStockAsync(int id, int quantity) {
            if (quantity <= 0)
                throw new ApiException(ApiErrorCode.BadRequest, "რაოდენობა უნდა იყოს 0-ზე მეტი", 400);

            var product = await _context.Products.FindAsync(id);
            if (product == null)
                throw new ApiException(ApiErrorCode.NotFound, "პროდუქტი ვერ მოიძებნა", 404);

            product.StockQuantity += quantity;

            if (product.StockQuantity > 0 && !product.IsActive) {
                product.IsActive = true;
            }

            await _context.SaveChangesAsync();

            return new { message = "მარაგი განახლდა", remainingStock = product.StockQuantity };
        }

        public async Task<object> DecreaseStockAsync(int id, int quantity) {
            if (quantity <= 0)
                throw new ApiException(ApiErrorCode.BadRequest, "რაოდენობა უნდა იყოს 0-ზე მეტი", 400);

            var affectedRows = await _context.Database.ExecuteSqlRawAsync(
                "UPDATE Products SET StockQuantity = StockQuantity - {0} WHERE Id = {1} AND IsActive = 1 AND StockQuantity >= {0}",
                quantity, id);

            if (affectedRows == 0) {
                // თუ არცერთი სვეტი არ შეიცვალა, ვამოწმებთ მიზეზს
                var prod = await _context.Products.FindAsync(id);
                if (prod == null || !prod.IsActive)
                    throw new ApiException(ApiErrorCode.NotFound, "პროდუქტი ვერ მოიძებნა ან არააქტიურია", 404);

                _logger.LogWarning($"უარი მარაგის შემცირებაზე (Race Condition დაცვა). პროდუქტი: {id}, მოთხოვნა: {quantity}, ნაშთი: {prod.StockQuantity}");
                throw new ApiException(ApiErrorCode.Conflict, $"არასაკმარისი მარაგი. დარჩენილია {prod.StockQuantity}", 69);
            }

            var updatedProduct = await _context.Products.FindAsync(id);
            if (updatedProduct!.StockQuantity == 0) {
                updatedProduct.IsActive = false;
                await _context.SaveChangesAsync();
                _logger.LogInformation($"პროდუქტი (ID: {id}) ავტომატურად დეაქტიურებულია მარაგის ამოწურვის გამო.");
            }

            return new {
                message = "მარაგი განახლდა",
                remainingStock = updatedProduct.StockQuantity,
                status = updatedProduct.IsActive ? "Active" : "Deactivated"
            };
        }
    }
}