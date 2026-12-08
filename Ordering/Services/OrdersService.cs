using BasisBank.Orders.Api.Data;
using BasisBank.Orders.Api.DTOs.Requests;
using BasisBank.Orders.Api.DTOs.Responses;
using BasisBank.Orders.Api.Entities;
using BasisBank.Orders.Api.Interfaces;
using BasisBank.SharedLib.DTOs;
using BasisBank.SharedLib.Exceptions;
using Microsoft.EntityFrameworkCore;
using System.Net.Http.Headers;

namespace BasisBank.Orders.Api.Services {
    public class OrdersService : IOrdersService {
        private readonly IHttpClientFactory _httpClientFactory;
        private readonly IHttpContextAccessor _httpContextAccessor;
        private readonly OrdersDbContext _context;
        private readonly ILogger<OrdersService> _logger;
        private readonly InventoryTokenService _inventoryTokenService;

        public OrdersService(IHttpClientFactory httpClientFactory, IHttpContextAccessor httpContextAccessor, OrdersDbContext context, ILogger<OrdersService> logger, InventoryTokenService inventoryTokenService) {
            _httpClientFactory = httpClientFactory;
            _httpContextAccessor = httpContextAccessor;
            _context = context;
            _logger = logger;
            _inventoryTokenService = inventoryTokenService;
        }

        public async Task<OrderStatus> UpdateStatusAsync(int id, OrderStatus newStatus) {
            if (!Enum.IsDefined(typeof(OrderStatus), newStatus)) {
                throw new ApiException(ApiErrorCode.Invalidშtatus, "Invalid status");
            }
            var order = await _context.Orders.Include(o => o.Items).FirstOrDefaultAsync(o => o.Id == id);
            if (order == null)
                throw new ApiException(ApiErrorCode.OrderNotFound, "The Order Not Found");

            var oldStatus = order.Status;
            if (oldStatus == newStatus)
                throw new ApiException(ApiErrorCode.OrderAlreadyRegistered, $"The Order is already in Status: {newStatus}");

            bool isOldActive = oldStatus == OrderStatus.Pending || oldStatus == OrderStatus.Confirmed;
            bool isNewActive = newStatus == OrderStatus.Pending || newStatus == OrderStatus.Confirmed;
            bool isOldFlop = oldStatus == OrderStatus.Rejected || oldStatus == OrderStatus.Cancelled;
            bool isNewFlop = newStatus == OrderStatus.Rejected || newStatus == OrderStatus.Cancelled;

            if (isOldActive && isNewFlop) {
                if (!await RestoreStockAsync(order))
                    throw new ApiException(ApiErrorCode.InternalServerError, "Error while restoring stock");
            }
            else if (isOldFlop && isNewActive) {
                if (!await DecreaseStockAsync(order))
                    throw new ApiException(ApiErrorCode.BadRequest, "Unable to decrease stock (Not enough items)");
            }

            order.Status = newStatus;
            await _context.SaveChangesAsync();
            return newStatus;
        }

        public async Task<OrderDetailedResponse> CreateOrderAsync(CreateOrderRequest request, int customerId, string idempotencyKey) {
            if (request == null) {
                throw new ApiException(ApiErrorCode.BadRequest, "BadRequest");
            }
            if (!string.IsNullOrEmpty(idempotencyKey)) {
                var existingOrder = await _context.Orders
                    .Include(o => o.Items)
                    .FirstOrDefaultAsync(o => o.IdempotencyKey == idempotencyKey && o.CustomerId == customerId);

                if (existingOrder != null) {
                    throw new ApiException(ApiErrorCode.CreateOrderconflict, $"Order is Already Registried (Order Id # {existingOrder.Id}).");
                }
            }

            var client = _httpClientFactory.CreateClient("ProductService");
            AttachToken(client);

            var checkRequest = request.Items.Select(i => new { i.ProductId, i.Quantity }).ToList();
            var response = await client.PostAsJsonAsync("products/check-stock-bulk", checkRequest);

            if (!response.IsSuccessStatusCode)
                throw new ApiException(ApiErrorCode.BadRequest, "Product service unavailable");

            var apiResponse = await response.Content.ReadFromJsonAsync<ApiResponse<List<ProductCheckResponse>>>();

            var productInfo = apiResponse?.Result;
            if (productInfo == null || !productInfo.Any()) {
                throw new ApiException(ApiErrorCode.BadRequest, "BadRequest");
            }
            if (productInfo.Count != request.Items.Count)
                throw new ApiException(ApiErrorCode.BadRequest, "Some products were not found");

            var newOrder = new Order {
                CustomerId = customerId,
                OrderDate = DateTime.UtcNow,
                Status = OrderStatus.Pending,
                TotalPrice = 0m,
                IdempotencyKey = idempotencyKey,
                Items = new List<OrderItem>()
            };

            foreach (var itemInfo in productInfo) {
                var requestItem = request.Items.FirstOrDefault(i => i.ProductId == itemInfo.ProductId);

                if (requestItem == null) {
                    throw new ApiException(ApiErrorCode.BadRequest, $"Product {itemInfo.ProductId} not found in request.");
                }
                if (requestItem.Quantity <= 0) {
                    throw new ApiException(ApiErrorCode.InvalidQuantity, "Please Enter Quantity");
                }
                if (requestItem.Price != itemInfo.CurrentPrice) {
                    throw new ApiException(ApiErrorCode.PriceMismatch,
                        $"Product With N:{itemInfo.ProductId} Price Mismatch. May be it was Changed, Please Try Again");
                }

                var orderItem = new OrderItem {
                    ProductId = itemInfo.ProductId,
                    Quantity = requestItem.Quantity,
                    Price = itemInfo.CurrentPrice
                };

                newOrder.Items.Add(orderItem);
                newOrder.TotalPrice += (orderItem.Price * orderItem.Quantity);
            }
            try {
                _context.Orders.Add(newOrder);
                await _context.SaveChangesAsync();
            }
            catch (Exception ex) {
                _logger.LogError(ex, "Failed to initialize order");
                throw new ApiException(ApiErrorCode.InternalServerError, "Error while saving order initialization");
            }

            if (!await DecreaseStockAsync(newOrder)) {
                newOrder.Status = OrderStatus.Rejected;
                await _context.SaveChangesAsync();

                throw new ApiException(ApiErrorCode.BadRequest, "Unable to decrease stock (Product is out of stock)");
            }
            return OrderDetailedResponse.FromEntity(newOrder);
        }

        public async Task<List<OrderDetailedResponse>> GetOrdersByCustomerAsync(int customerId, bool isAdmin, OrderQueryRequest queryDto) {
            var query = _context.Orders.Include(o => o.Items).AsQueryable();

            if (!isAdmin) {
                query = query.Where(o => o.CustomerId == customerId);
            }

            if (queryDto.Status.HasValue) {
                query = query.Where(o => o.Status == queryDto.Status.Value);
            }

            var orders = await query
                .OrderBy(o => o.OrderDate)
                .Skip((queryDto.PageNumber - 1) * queryDto.PageSize)
                .Take(queryDto.PageSize)
                .ToListAsync();

            return orders.Select(OrderDetailedResponse.FromEntity).ToList();
        }

        public async Task<OrderDetailedResponse> GetOrderByIdAsync(int id, int customerId, bool isAdmin) {
            var query = _context.Orders.Include(o => o.Items).AsQueryable();
            if (!isAdmin)
                query = query.Where(o => o.CustomerId == customerId);

            var order = await query.FirstOrDefaultAsync(o => o.Id == id);
            if (order == null)
                throw new ApiException(ApiErrorCode.NotFound, "Order not found");

            return OrderDetailedResponse.FromEntity(order);
        }

        public async Task<string> CancelOrderByUserAsync(int id, int customerId) {
            var order = await _context.Orders.Include(o => o.Items).FirstOrDefaultAsync(o => o.Id == id && o.CustomerId == customerId);
            if (order == null)
                throw new ApiException(ApiErrorCode.NotFound, "Order not found");

            if (order.Status != OrderStatus.Pending) {
                throw new ApiException(ApiErrorCode.CancellationError, "Cancellation is not possible..");
            }

            if (!await RestoreStockAsync(order))
                throw new ApiException(ApiErrorCode.RestorStockError, "Failed to restore stock");

            order.Status = OrderStatus.Cancelled;
            await _context.SaveChangesAsync();
            return "Success";
        }

        private void AttachToken(HttpClient client) {
            var token = _httpContextAccessor.HttpContext?.Request.Headers["Authorization"].ToString();
            if (!string.IsNullOrEmpty(token))
                client.DefaultRequestHeaders.Add("Authorization", token);
        }

        private async Task<bool> RestoreStockAsync(Order order) {
            var client = _httpClientFactory.CreateClient("ProductService");
            AttachInventoryToken(client);
            foreach (var item in order.Items) {
                var res = await client.PutAsync($"products/{item.ProductId}/increase-stock?quantity={item.Quantity}", null);
                if (!res.IsSuccessStatusCode)
                    return false;
            }
            return true;
        }

        private async Task<bool> DecreaseStockAsync(Order order) {
            var client = _httpClientFactory.CreateClient("ProductService");
            AttachInventoryToken(client);
            var decreased = new List<OrderItem>();
            foreach (var item in order.Items) {
                var res = await client.PutAsync($"products/{item.ProductId}/decrease-stock?quantity={item.Quantity}", null);
                if (!res.IsSuccessStatusCode) {
                    await RollbackStockAsync(decreased, client);
                    return false;
                }
                decreased.Add(item);
            }
            return true;
        }

        private async Task RollbackStockAsync(List<OrderItem> items, HttpClient client) {
            foreach (var item in items) {
                try { await client.PutAsync($"products/{item.ProductId}/increase-stock?quantity={item.Quantity}", null); }
                catch (Exception ex) { _logger.LogCritical(ex, "Rollback failed for product {ProductId}", item.ProductId); }
            }
        }

        private void AttachInventoryToken(HttpClient client) {
            client.DefaultRequestHeaders.Authorization =
                new AuthenticationHeaderValue("Bearer", _inventoryTokenService.CreateToken());
        }
    }
}
