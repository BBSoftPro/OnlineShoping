using BasisBank.Orders.Api.Data;
using BasisBank.Orders.Api.Entities;
using BasisBank.Orders.Api.Interfaces;
using BasisBank.SharedLib.Exceptions;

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
        public async Task<string> CancelAsync(Order order) {
            var stockRestored = await RestoreStockAsync(order);
            if (!stockRestored)
                throw new ApiException(ApiErrorCode.InternalServerError, "დაფიქსირდა შეცდომა.", 500);

            order.Status = OrderStatus.Cancelled;
            await _context.SaveChangesAsync();

            return "Success";
        }

        public async Task<bool> RestoreStockAsync(Order order) {
            var client = _httpClientFactory.CreateClient("ProductService");
            var currentToken = _httpContextAccessor.HttpContext?.Request.Headers["Authorization"].ToString();
            if (!string.IsNullOrEmpty(currentToken)) {
                client.DefaultRequestHeaders.Add("Authorization", currentToken);
            }
            foreach (var item in order.Items) {
                var response = await client.PutAsync($"products/{item.ProductId}/increase-stock?quantity={item.Quantity}", null);

                if (!response.IsSuccessStatusCode) {
                    _logger.LogError($"მარაგის აღდგენა ვერ მოხერხდა: {item.ProductId}");
                    return false;
                }
            }
            return true;
        }

        public async Task<bool> DecreaseStockAsync(Order order) {
            var client = _httpClientFactory.CreateClient("ProductService");
            var currentToken = _httpContextAccessor.HttpContext?.Request.Headers["Authorization"].ToString();

            if (!string.IsNullOrEmpty(currentToken)) {
                client.DefaultRequestHeaders.Add("Authorization", currentToken);
            }

            var decreasedItems = new List<OrderItem>();

            foreach (var item in order.Items) {
                var response = await client.PutAsync($"products/{item.ProductId}/decrease-stock?quantity={item.Quantity}", null);

                if (!response.IsSuccessStatusCode) {
                    _logger.LogError($"მარაგის შემცირება ვერ მოხერხდა პროდუქტზე: {item.ProductId}");
                    // თუ რომელიმე პროდუქტზე გაფუჭდა, აქამდე რაც შევამცირეთ, იმათ უკან ვყრით (Rollback)
                    await RollbackStockAsync(decreasedItems, client);
                    return false;
                }
                decreasedItems.Add(item);
            }
            return true;
        }
        public async Task RollbackStockAsync(List<OrderItem> items, HttpClient client) {
            foreach (var item in items) {
                try {
                    await client.PutAsync($"products/{item.ProductId}/increase-stock?quantity={item.Quantity}", null);
                }
                catch (Exception ex) {
                    _logger.LogCritical(ex, $"კრიტიკული შეცდომა: Rollback-ის დროს ვეღარ მოხერხდა პროდუქტის მარაგის აღდგენა: {item.ProductId}");
                }
            }
        }
    }
}
