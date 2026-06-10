using Azure.Core;
using BasisBank.Orders.Api.Data;
using BasisBank.Orders.Api.Entities;
using BasisBank.Orders.Api.Interfaces;
using BasisBank.SharedLib.Exceptions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BasisBank.Orders.Api.Services {
    public class OrdersService: IOrdersService {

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
            var stockRestored = await RestoreStockAsync1(order);
            if (!stockRestored)
                throw new ApiException(ApiErrorCode.InternalServerError, "დაფიქსირდა შეცდომა.", 500);

            order.Status = OrderStatus.Cancelled;
            await _context.SaveChangesAsync();

            return "Success";
        }

         private async Task<bool> RestoreStockAsync1(Order order) {
            // სახელი უნდა იყოს ზუსტად ისეთივე, როგორიც CreateOrder-შია!
            var client = _httpClientFactory.CreateClient("ProductService");
            // 🛠️ ამოვიღებთ შემოსული რექვესთიდან ტოკენს (Bearer eyJhbG...)
            var currentToken = _httpContextAccessor.HttpContext?.Request.Headers["Authorization"].ToString();
            // 🛠️ თუ ტოკენი არსებობს, ავტომატურად ვაყოლებთ Product API-სთან რექვესთს
            if (!string.IsNullOrEmpty(currentToken)) {
                client.DefaultRequestHeaders.Add("Authorization", currentToken);
            }
            foreach (var item in order.Items) {
                // ლოგიკა იგივე რჩება
                var response = await client.PutAsync($"products/{item.ProductId}/increase-stock?quantity={item.Quantity}", null);

                if (!response.IsSuccessStatusCode) {
                    _logger.LogError($"მარაგის აღდგენა ვერ მოხერხდა: {item.ProductId}");
                    return false;
                }
            }
            return true;
        }
    }
}
