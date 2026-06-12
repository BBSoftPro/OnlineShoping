using BasisBank.Orders.Api.Data;
using BasisBank.Orders.Api.DTOs.Requests;
using BasisBank.Orders.Api.DTOs.Responses;
using BasisBank.Orders.Api.Entities;
using BasisBank.Orders.Api.Interfaces;
using BasisBank.SharedLib.DTOs;
using BasisBank.SharedLib.Exceptions;
using Microsoft.EntityFrameworkCore;

namespace BasisBank.Orders.Api.Services {
    public class OrdersService : IOrdersService {
        private readonly IHttpClientFactory _httpClientFactory;
        private readonly IHttpContextAccessor _httpContextAccessor;
        private readonly OrdersDbContext _context;
        private readonly ILogger<OrdersService> _logger;

        public OrdersService(IHttpClientFactory httpClientFactory, IHttpContextAccessor httpContextAccessor, OrdersDbContext context, ILogger<OrdersService> logger) {
            _httpClientFactory = httpClientFactory;
            _httpContextAccessor = httpContextAccessor;
            _context = context;
            _logger = logger;
        }

        // 1. ადმინის მიერ სტატუსის მართვა (მარაგების ავტომატური კორექციით)
        public async Task<OrderStatus> UpdateStatusAsync(int id, OrderStatus newStatus) {
            var order = await _context.Orders.Include(o => o.Items).FirstOrDefaultAsync(o => o.Id == id);
            if (order == null)
                throw new ApiException(ApiErrorCode.NotFound, "The Order Not Found", 404);

            var oldStatus = order.Status;
            if (oldStatus == newStatus)
                throw new ApiException(ApiErrorCode.BadRequest, $"The Order is already in Status: {newStatus}", 400);

            bool isOldActive = oldStatus == OrderStatus.Pending || oldStatus == OrderStatus.Confirmed;
            bool isNewActive = newStatus == OrderStatus.Pending || newStatus == OrderStatus.Confirmed;
            bool isOldFlop = oldStatus == OrderStatus.Rejected || oldStatus == OrderStatus.Cancelled;
            bool isNewFlop = newStatus == OrderStatus.Rejected || newStatus == OrderStatus.Cancelled;

            if (isOldActive && isNewFlop) {
                if (!await RestoreStockAsync(order))
                    throw new ApiException(ApiErrorCode.InternalServerError, "Error while restoring stock", 500);
            }
            else if (isOldFlop && isNewActive) {
                if (!await DecreaseStockAsync(order))
                    throw new ApiException(ApiErrorCode.BadRequest, "Unable to decrease stock (Not enough items)", 400);
            }

            order.Status = newStatus;
            await _context.SaveChangesAsync();
            return newStatus;
        }

        public async Task<OrderDetailedResponse> CreateOrderAsync(CreateOrderRequest request, int customerId) {
            var client = _httpClientFactory.CreateClient("ProductService");
            AttachToken(client);

            var checkRequest = request.Items.Select(i => new { i.ProductId, i.Quantity }).ToList();
            var response = await client.PostAsJsonAsync("products/check-stock-bulk", checkRequest);

            if (!response.IsSuccessStatusCode)
                throw new ApiException(ApiErrorCode.BadRequest, "Product service unavailable", 400);

            var apiResponse = await response.Content.ReadFromJsonAsync<ApiResponse<List<ProductCheckResponse>>>();

            var productInfo = apiResponse?.Result ?? new List<ProductCheckResponse>();
            if (productInfo.Count != request.Items.Count)
                throw new ApiException(ApiErrorCode.BadRequest, "Some products were not found", 400);

            var newOrder = new Order {
                CustomerId = customerId,
                OrderDate = DateTime.UtcNow,
                Status = OrderStatus.Pending,
                TotalPrice = 0m,
                Items = new List<OrderItem>()
            };

            foreach (var itemInfo in productInfo) {
                var requestedQty = request.Items.First(i => i.ProductId == itemInfo.ProductId).Quantity;
                var orderItem = new OrderItem { ProductId = itemInfo.ProductId, Quantity = requestedQty, Price = itemInfo.CurrentPrice };
                newOrder.Items.Add(orderItem);
                newOrder.TotalPrice += (orderItem.Price * orderItem.Quantity);
            }

            if (!await DecreaseStockAsync(newOrder))
                throw new ApiException(ApiErrorCode.BadRequest, "Error while updating stock", 400);

            try {
                _context.Orders.Add(newOrder);
                await _context.SaveChangesAsync();
            }
            catch (Exception ex) {
                _logger.LogError(ex, "Failed to save order, rolling back stock");
                await RollbackStockAsync(newOrder.Items.ToList(), client);
                throw new ApiException(ApiErrorCode.InternalServerError, "Internal error, stock restored.", 500);
            }

            return OrderDetailedResponse.FromEntity(newOrder);
        }

        public async Task<List<OrderDetailedResponse>> GetOrdersByCustomerAsync(int customerId, bool isAdmin, OrderQueryRequest queryDto) {
            var query = _context.Orders.Include(o => o.Items).AsQueryable();

            // 1. უსაფრთხოების ფილტრი (იუზერს მხოლოდ თავისი, ადმინს - ყველასი)
            if (!isAdmin) {
                query = query.Where(o => o.CustomerId == customerId);
            }

            // 2. სტატუსით ფილტრაცია (თუ ჩამოსაშლელი სიიდან აირჩიეს კონკრეტული სტატუსი)
            if (queryDto.Status.HasValue) {
                query = query.Where(o => o.Status == queryDto.Status.Value);
            }

            // 3. ფეიჯინგი (Pagination) და სორტირება უახლესის მიხედვით
            var orders = await query
                .OrderByDescending(o => o.OrderDate)
                .Skip((queryDto.PageNumber - 1) * queryDto.PageSize) // გამოტოვე წინა გვერდები
                .Take(queryDto.PageSize)                             // წამოიღე მხოლოდ ლიმიტირებული რაოდენობა
                .ToListAsync();

            return orders.Select(OrderDetailedResponse.FromEntity).ToList();
        }

        // 3. შეკვეთის წამოღება (იდეალური ვერსია - ადმინი ხედავს ყველას, იუზერი მარტო თავისას)
        public async Task<OrderDetailedResponse> GetOrderByIdAsync(int id, int customerId, bool isAdmin) {
            var query = _context.Orders.Include(o => o.Items).AsQueryable();
            if (!isAdmin)
                query = query.Where(o => o.CustomerId == customerId);

            var order = await query.FirstOrDefaultAsync(o => o.Id == id);
            if (order == null)
                throw new ApiException(ApiErrorCode.NotFound, "Order not found", 404);

            return OrderDetailedResponse.FromEntity(order);
        }

        // 4. მომხმარებლის მიერ გაუქმება (მხოლოდ PENDING სტატუსზე)
        public async Task<string> CancelOrderByUserAsync(int id, int customerId) {
            var order = await _context.Orders.Include(o => o.Items).FirstOrDefaultAsync(o => o.Id == id && o.CustomerId == customerId);
            if (order == null)
                throw new ApiException(ApiErrorCode.NotFound, "შეკვეთა ვერ მოიძებნა", 404);

            if (order.Status != OrderStatus.Pending) {
                throw new ApiException(ApiErrorCode.BadRequest, "გაუქმება დასაშვებია მხოლოდ Pending სტატუსის შეკვეთებისთვის.", 400);
            }

            if (!await RestoreStockAsync(order))
                throw new ApiException(ApiErrorCode.InternalServerError, "მარაგის აღდგენისას მოხდა შეცდომა", 500);

            order.Status = OrderStatus.Cancelled;
            await _context.SaveChangesAsync();
            return "Success";
        }

        // დამხმარე პრივატული მეთოდები
        private void AttachToken(HttpClient client) {
            var token = _httpContextAccessor.HttpContext?.Request.Headers["Authorization"].ToString();
            if (!string.IsNullOrEmpty(token))
                client.DefaultRequestHeaders.Add("Authorization", token);
        }

        private async Task<bool> RestoreStockAsync(Order order) {
            var client = _httpClientFactory.CreateClient("ProductService");
            AttachToken(client);
            foreach (var item in order.Items) {
                var res = await client.PutAsync($"products/{item.ProductId}/increase-stock?quantity={item.Quantity}", null);
                if (!res.IsSuccessStatusCode)
                    return false;
            }
            return true;
        }

        private async Task<bool> DecreaseStockAsync(Order order) {
            var client = _httpClientFactory.CreateClient("ProductService");
            AttachToken(client);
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
    }
}