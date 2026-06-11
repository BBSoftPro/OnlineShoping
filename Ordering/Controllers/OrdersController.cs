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
using System.Data;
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
            _ordersService = ordersService;
            _logger = logger;
        }

        // UpdateStatus =======================================================
        [HttpPatch("{id}/status")]
        [Authorize(Policy = "MfaRequired", Roles = "Admin")]
        public async Task<ApiResponse<OrderStatus>> UpdateStatus([FromRoute] int id, [FromQuery] OrderStatus newStatus) {

            _logger.LogInformation($"ადმინი ცვლის შეკვეთის #{id} სტატუსს. ახალი სტატუსი: {newStatus}");

            var order = await _context.Orders
                .Include(o => o.Items)
                .FirstOrDefaultAsync(o => o.Id == id);

            if (order == null)
                throw new ApiException(ApiErrorCode.NotFound, "The Order Not Found", 404);

            var oldStatus = order.Status;

            // 1. თუ ზუსტად იგივე სტატუსს ანიჭებს
            if (oldStatus == newStatus)
                throw new ApiException(ApiErrorCode.BadRequest, $"The Order is already in Status: {newStatus}", 400);

            // დამხმარე ბულიანები ჯგუფების გასამარტივებლად
            bool isOldActive = oldStatus == OrderStatus.Pending || oldStatus == OrderStatus.Confirmed;
            bool isNewActive = newStatus == OrderStatus.Pending || newStatus == OrderStatus.Confirmed;

            bool isOldFlop = oldStatus == OrderStatus.Rejected || oldStatus == OrderStatus.Cancelled;
            bool isNewFlop = newStatus == OrderStatus.Rejected || newStatus == OrderStatus.Cancelled;

            // 🎯 ქეისი ა: გადასვლა აქტიურიდან გაუქმებულში (მარაგის აღდგენა საჭიროა)
            if (isOldActive && isNewFlop) {
                _logger.LogInformation($"შეკვეთა #{id} უქმდება. ხდება მარაგის აღდგენა (Increase)...");
                var stockRestored = await _ordersService.RestoreStockAsync(order); // შენი სერვისის მეთოდი
                if (!stockRestored)
                    throw new ApiException(ApiErrorCode.InternalServerError, "მარაგის აღდგენისას მოხდა შეცდომა", 500);
            }
            // 🎯 ქეისი ბ: გადასვლა გაუქმებულიდან ისევ აქტიურში (მარაგის ხელახლა ჩამოჭრა საჭიროა)
            else if (isOldFlop && isNewActive) {
                _logger.LogInformation($"შეკვეთა #{id} ბრუნდება აქტიურში. ხდება მარაგის ხელახლა ჩამოჭრა (Decrease)...");

                // 🔥 სერვისში უნდა გქონდეს მეთოდი, რომელიც მარაგს აკლებს (Drop/Decrease)
                var stockDecreased = await _ordersService.DecreaseStockAsync(order);
                if (!stockDecreased)
                    throw new ApiException(ApiErrorCode.BadRequest, "მარაგის ხელახლა ჩამოჭრისას მოხდა შეცდომა (შესაძლოა ნაშთი არ არის)", 400);
            }
            // 🎯 ქეისი გ: შიდა გადასვლები (Pending <-> Confirmed) ან (Rejected <-> Cancelled)
            else {
                _logger.LogInformation($"ხდება შიდა სტატუსის ცვლილება ({oldStatus} -> {newStatus}). მარაგები ხელუხლებელია.");
            }

            // სტატუსის საბოლოო განახლება ბაზაში
            order.Status = newStatus;
            await _context.SaveChangesAsync();

            return new ApiResponse<OrderStatus>(newStatus, httpCode: 200);
        }

        // CreateOrder =======================================================
        [HttpPost("create-order")]
        [Authorize(Policy = "MfaRequired", Roles = "User")]
        public async Task<ActionResult<OrderDetailedResponse>> CreateOrder([FromBody] CreateOrderRequest request) {

            var userIdClaim = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
            if (string.IsNullOrEmpty(userIdClaim)) {
                throw new ApiException(ApiErrorCode.Unauthorized, "მომხმარებლის იდენტიფიკაცია ვერ მოხერხდა", 401);
            }
            int customerId = int.Parse(userIdClaim);

            var client = _httpClientFactory.CreateClient("ProductService");

            var currentToken = Request.Headers["Authorization"].ToString();

            if (!string.IsNullOrEmpty(currentToken)) {
                client.DefaultRequestHeaders.Add("Authorization", currentToken);
            }
            var checkRequest = request.Items.Select(i => new {
                i.ProductId,
                i.Quantity
            }).ToList();
            var response = await client.PostAsJsonAsync("products/check-stock-bulk", checkRequest);

            if (!response.IsSuccessStatusCode) {
                throw new ApiException(ApiErrorCode.BadRequest, "პროდუქტები არ არის მარაგში ან სერვისი მიუწვდომელია", 400);
            }

            var productInfo = await response.Content.ReadFromJsonAsync<List<ProductCheckResponse>>()
                              ?? new List<ProductCheckResponse>();

            if (productInfo.Count != request.Items.Count) {
                throw new ApiException(ApiErrorCode.BadRequest, "ზოგიერთი თქვენი პროდუქტი ვერ მოიძებნა მარაგში", 400);
            }

            var newOrder = new Order {
                CustomerId = customerId,
                OrderDate = DateTime.UtcNow,
                Status = OrderStatus.Pending,
                TotalPrice = 0,
                Items = new List<OrderItem>()
            };

            foreach (var itemInfo in productInfo) {
                var requestedQty = request.Items.First(i => i.ProductId == itemInfo.ProductId).Quantity;

                var orderItem = new OrderItem {
                    ProductId = itemInfo.ProductId,
                    Quantity = requestedQty,
                    Price = itemInfo.CurrentPrice
                };

                newOrder.Items.Add(orderItem);
                newOrder.TotalPrice += (orderItem.Price * orderItem.Quantity);
            }

            var decreasedItems = new List<OrderItem>();
            foreach (var item in newOrder.Items) {
                var res = await client.PutAsync($"products/{item.ProductId}/decrease-stock?quantity={item.Quantity}", null);

                if (!res.IsSuccessStatusCode) {
                    _logger.LogError($"მარაგის შემცირება ვერ მოხერხდა: {item.ProductId}");
                    await _ordersService.RollbackStockAsync(decreasedItems, client);
                    throw new ApiException(ApiErrorCode.BadRequest, "მარაგის განახლებისას მოხდა შეცდომა", 400);
                }
            }

            try {
                _context.Orders.Add(newOrder);
                await _context.SaveChangesAsync();
            }
            catch (Exception ex) {
                await _ordersService.RollbackStockAsync(newOrder.Items.ToList(), client);
                throw new ApiException(ApiErrorCode.InternalServerError, "შეკვეთის გაფორმებისას მოხდა შიდა შეცდომა, მარაგები შენარჩუნებულია", 500);
            }

            var responseData = OrderDetailedResponse.FromEntity(newOrder);

            var result = new ApiResponse<OrderDetailedResponse>(responseData, httpCode: 200);

            return Ok(result);
        }

        // GetOrderById =======================================================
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
            var result = OrderDetailedResponse.FromEntity(order);
            return Ok(new ApiResponse<OrderDetailedResponse>(result));
        }

        // CancelOrder =======================================================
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

        // RollbackStockAsync =======================================================


    }
}
