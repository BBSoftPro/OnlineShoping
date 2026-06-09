using BasisBank.Orders.Api.Data;
using BasisBank.Orders.Api.DTOs.Requests;
using BasisBank.Orders.Api.DTOs.Responses;
using BasisBank.Orders.Api.Entities;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;

namespace BasisBank.Orders.Api.Controllers {
    [ApiController]
    [Route("api/[controller]")]
    [Authorize] // require authenticated user by default
    public class OrdersController : ControllerBase {

        private readonly OrdersDbContext _context;
        private readonly IHttpClientFactory _httpClientFactory;
        private readonly ILogger<OrdersController> _logger;

        public OrdersController(OrdersDbContext context, IHttpClientFactory httpClientFactory, ILogger<OrdersController> logger) {
            _context = context;
            _httpClientFactory = httpClientFactory;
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

            // 1. ვამზადებთ ბალკ შემოწმებას (ID + რაოდენობა)
            var checkRequest = request.Items.Select(i => new {
                i.ProductId,
                i.Quantity
            }).ToList();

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
            try {
                _context.Orders.Add(newOrder);
                await _context.SaveChangesAsync();
            }
            catch (Exception ex) {
                _logger.LogError(ex, "შეკვეთის ბაზაში შენახვა ჩავარდა! ვიწყებთ მარაგების სრულ Rollback-ს.");
                await RollbackStockAsync(newOrder.Items.ToList(), client); // სრული Rollback
                return StatusCode(500, "შეკვეთის გაფორმებისას მოხდა შიდა შეცდომა, მარაგები შენარჩუნებულია.");
            }
            // 5. ვინახავთ შეკვეთას ჩვენს ბაზაში
            _context.Orders.Add(newOrder);
            await _context.SaveChangesAsync();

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
            var order = await _context.Orders
                .Include(o => o.Items)
                .FirstOrDefaultAsync(o => o.Id == id);

            if (order == null)
                return NotFound($"შეკვეთა ID-ით {id} ვერ მოიძებნა.");

            return Ok(OrderDetailedResponse.FromEntity(order));
        }

        // Cancel order: require full-access token (User role)
        [HttpPost("{id}/cancel")]
        [Authorize(Policy = "MfaRequired", Roles = "User")]
        public async Task<IActionResult> CancelOrder(int id) {
            var order = await _context.Orders
                .Include(o => o.Items)
                .FirstOrDefaultAsync(o => o.Id == id);

            return order switch {
                null => NotFound("შეკვეთა ვერ მოიძებნა."),
                { Status: OrderStatus.Cancelled } => BadRequest("შეკვეთა უკვე გაუქმებულია."),
                { Status: OrderStatus.Rejected } => BadRequest("შეკვეთა უკვე უარყოფილია, გაუქმება შეუძლებელია"),
                { Status: OrderStatus.Confirmed } => BadRequest("შეკვეთა უკვე დადასტურებულია.გაუქმება შეუძლებელია"),
                { Status: not OrderStatus.Pending } => BadRequest("გაუქმება შესაძლებელია მხოლოდ Pending სტატუსის შემთხვევაში."),
                _ => await ExecuteCancel(order)
            };
        }

        private async Task<IActionResult> ExecuteCancel(Order order) {
            var stockRestored = await RestoreStockAsync(order);
            if (!stockRestored)
                return StatusCode(500, "მარაგის აღდგენისას მოხდა შეცდომა.");

            order.Status = OrderStatus.Cancelled;
            await _context.SaveChangesAsync();

            return Ok("შეკვეთა წარმატებით გაუქმდა.");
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
