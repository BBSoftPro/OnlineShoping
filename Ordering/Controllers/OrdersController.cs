using BasisBank.Orders.Api.Data;
using BasisBank.Orders.Api.DTOs.Requests;
using BasisBank.Orders.Api.DTOs.Responses;
using BasisBank.Orders.Api.Entities;
using BasisBank.Orders.Api.Interfaces;
using BasisBank.SharedLib.DTOs;
using BasisBank.SharedLib.Exceptions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;

namespace BasisBank.Orders.Api.Controllers {
    [ApiController]
    [Route("api/[controller]")]
    [Authorize] // require authenticated user by default
    public class OrdersController : ControllerBase {

        private readonly IOrdersService _ordersService;
        private readonly OrdersDbContext _context;
        private readonly IHttpClientFactory _httpClientFactory;
        private readonly ILogger<OrdersController> _logger;

        public OrdersController(OrdersDbContext context, IHttpClientFactory httpClientFactory, IOrdersService ordersService, ILogger<OrdersController> logger) {
            _context = context;
            _httpClientFactory = httpClientFactory;
            _ordersService = ordersService; // 👈 აი ეს აკლდა!
            _logger = logger;
        }

        // Admin-only: update status — require full-access token
        [HttpPatch("{id}/status")]
        [Authorize(Policy = "MfaRequired", Roles = "Admin")]
        public async Task<IActionResult> UpdateStatus(int id, [FromBody] OrderStatus newStatus) {
            var order = await _context.Orders
                .Include(o => o.Items)
                .FirstOrDefaultAsync(o => o.Id == id);

            if (order == null)
                return NotFound("შეკვეთა ვერ მოიძებნა.");

            // თუ მენეჯერი აუქმებს ან რეჯექტს უკეთებს Pending შეკვეთას
            if ((newStatus == OrderStatus.Cancelled || newStatus == OrderStatus.Rejected)
                 && order.Status == OrderStatus.Pending) {
                var stockRestored = await RestoreStockAsync(order);
                if (!stockRestored)
                    return StatusCode(500, "მარაგის აღდგენისას მოხდა შეცდომა.");
            }

            // სტატუსის უბრალო განახლება (მაგ: Shipped, Completed და ა.შ.)
            order.Status = newStatus;
            await _context.SaveChangesAsync();

            return Ok($"შეკვეთის სტატუსი განახლდა: {newStatus}");
        }

        // Create order: require full-access token (User role)
        [HttpPost("create-order")]
        [Authorize(Policy = "MfaRequired", Roles = "User")]
        public async Task<ActionResult<OrderDetailedResponse>> CreateOrder([FromBody] CreateOrderRequest request) {

            var userIdClaim = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
            if (string.IsNullOrEmpty(userIdClaim)) {
                return Unauthorized("მომხმარებლის იდენტიფიკაცია ვერ მოხერხდა.");
            }
            int customerId = int.Parse(userIdClaim);

            var client = _httpClientFactory.CreateClient("ProductService");

            // 🛠️ ვამზადებთ ბალკ შემოწმებას (ID + რაოდენობა)
            var checkRequest = request.Items.Select(i => new {
                i.ProductId,
                i.Quantity
            }).ToList();


            // 🛠️ ამოვიღებთ შემოსული რექვესთიდან ტოკენს (Bearer eyJhbG...)
            var currentToken = Request.Headers["Authorization"].ToString();

            // 🛠️ თუ ტოკენი არსებობს, ავტომატურად ვაყოლებთ Product API-სთან რექვესთს
            if (!string.IsNullOrEmpty(currentToken)) {
                client.DefaultRequestHeaders.Add("Authorization", currentToken);
            }

            var response = await client.PostAsJsonAsync("products/check-stock-bulk", checkRequest);

            if (!response.IsSuccessStatusCode) {
                return BadRequest("პროდუქტები არ არის მარაგში ან სერვისი მიუწვდომელია.");
            }

            // 2. ვიღებთ ინფორმაციას (მხოლოდ ერთხელ ვკითხულობთ Content-ს!)
            var productInfo = await response.Content.ReadFromJsonAsync<List<ProductCheckResponse>>()
                              ?? new List<ProductCheckResponse>();

            // ვამოწმებთ, ყველა მოთხოვნილი პროდუქტი თუ მოიძებნა
            if (productInfo.Count != request.Items.Count) {
                return BadRequest("ზოგიერთი თქვენი პროდუქტი ვერ მოიძებნა მარაგში.");
            }

            // 3. ვქმნით შეკვეთების ობიექტს (Pending სტატუსით)
            var newOrder = new Order {
                CustomerId = customerId,
                OrderDate = DateTime.UtcNow,
                Status = OrderStatus.Pending,
                TotalPrice = 0,
                Items = new List<OrderItem>()
            };

            foreach (var itemInfo in productInfo) {
                // ვიღებთ რაოდენობას ორიგინალი მოთხოვნიდან
                var requestedQty = request.Items.First(i => i.ProductId == itemInfo.ProductId).Quantity;

                var orderItem = new OrderItem {
                    ProductId = itemInfo.ProductId,
                    Quantity = requestedQty,
                    Price = itemInfo.CurrentPrice // ფასი მოდის ბაზიდან (უსაფრთხოა)
                };

                newOrder.Items.Add(orderItem);
                newOrder.TotalPrice += (orderItem.Price * orderItem.Quantity);
            }


            // 4. ვამცირებთ მარაგს (სანამ ჩვენს ბაზაში ჩავწერთ)

            var decreasedItems = new List<OrderItem>();
            foreach (var item in newOrder.Items) {
                var res = await client.PutAsync($"products/{item.ProductId}/decrease-stock?quantity={item.Quantity}", null);

                if (!res.IsSuccessStatusCode) {
                    _logger.LogError($"მარაგის შემცირება ვერ მოხერხდა: {item.ProductId}");
                    await RollbackStockAsync(decreasedItems, client);
                    return BadRequest("მარაგის განახლებისას მოხდა შეცდომა.");
                }
            }
            //  ვინახავთ შეკვეთას ჩვენს ბაზაში
            try {
                _context.Orders.Add(newOrder);
                await _context.SaveChangesAsync();
            }
            catch (Exception ex) {
                _logger.LogError(ex, "შეკვეთის ბაზაში შენახვა ჩავარდა! ვიწყვევთ მარაგების სრულ Rollback-ს.");
                await RollbackStockAsync(newOrder.Items.ToList(), client); // სრული Rollback
                return StatusCode(500, "შეკვეთის გაფორმებისას მოხდა შიდა შეცდომა, მარაგები შენარჩუნებულია.");
            }

            // 6. ვაბრუნებთ შექმნილ რესურსს
            return CreatedAtAction(
                nameof(GetOrderById),
                new { id = newOrder.Id },
                OrderDetailedResponse.FromEntity(newOrder)
            );
        }

        [HttpGet("{id}")]
        [Authorize(Roles = "User,Admin")]
        public async Task<ActionResult<OrderDetailedResponse>> GetOrderById(int id) {
            var userIdClaim = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
            if (string.IsNullOrEmpty(userIdClaim)) {
                return Unauthorized("მომხმარებლის იდენტიფიკაცია ვერ მოხერხდა.");
            }
            int customerId = int.Parse(userIdClaim);

            var order = await _context.Orders
                .Include(o => o.Items)
                .FirstOrDefaultAsync(o => o.Id == id && o.CustomerId == customerId);

            if (order == null)
                return NotFound($"შეკვეთა ID-ით {id} ვერ მოიძებნა.");

            return Ok(OrderDetailedResponse.FromEntity(order));
        }

        // Cancel order: require full-access token (User role)
        [HttpPost("{id}/cancel")]
        [Authorize(Policy = "MfaRequired", Roles = "User")]
        public async Task<IActionResult> CancelOrder(int id) {

            var userIdClaim = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
            if (string.IsNullOrEmpty(userIdClaim)) {
                return Unauthorized("მომხმარებლის იდენტიფიკაცია ვერ მოხერხდა.");
            }
            int customerId = int.Parse(userIdClaim);
            var order = await _context.Orders
                .Include(o => o.Items)
                .FirstOrDefaultAsync(o => o.Id == id && o.CustomerId == customerId);

            if (order == null)
                return NotFound("შეკვეთა ვერ მოიძებნა.");

            if (order.CustomerId != customerId && !User.IsInRole("Admin")) {
                return Forbid();
            }

            var result = order switch {
                { Status: OrderStatus.Cancelled } => throw new ApiException(ApiErrorCode.BadRequest, "Order already canceled", 400),
                { Status: OrderStatus.Rejected } => throw new ApiException(ApiErrorCode.BadRequest, "Order already rejected, cancellation not possible", 400),
                { Status: OrderStatus.Confirmed } => throw new ApiException(ApiErrorCode.BadRequest, "Order already confirmed, cancellation not possible", 400),
                { Status: not OrderStatus.Pending } => throw new ApiException(ApiErrorCode.BadRequest, "Cancellation is only possible in case of Pending status", 400),
                _ => await _ordersService.CancelAsync(order)
            };
            return Ok(new ApiResponse<string>(result));
        }

        private async Task RollbackStockAsync(List<OrderItem> items, HttpClient client) {
            foreach (var item in items) {
                try {
                    await client.PutAsync($"products/{item.ProductId}/increase-stock?quantity={item.Quantity}", null);
                }
                catch (Exception ex) {
                    _logger.LogCritical(ex, $"კრიტიკული შეცდომა: Rollback-ის დროს ვეღარ მოხერხდა პროდუქტის მარაგის აღდგენა: {item.ProductId}");
                }
            }
        }
        private async Task<bool> RestoreStockAsync(Order order) {
            // სახელი უნდა იყოს ზუსტად ისეთივე, როგორიც CreateOrder-შია!
            var client = _httpClientFactory.CreateClient("ProductService");
            // 🛠️ ამოვიღებთ შემოსული რექვესთიდან ტოკენს (Bearer eyJhbG...)
            var currentToken = Request.Headers["Authorization"].ToString();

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
