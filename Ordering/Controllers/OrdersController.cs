using BasisBank.Orders.Api.DTOs.Requests;
using BasisBank.Orders.Api.DTOs.Responses;
using BasisBank.Orders.Api.Entities;
using BasisBank.Orders.Api.Interfaces;
using BasisBank.SharedLib.DTOs;
using BasisBank.SharedLib.Exceptions;
using BasisBank.SharedLib.Filters;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.Security.Claims;

namespace BasisBank.Orders.Api.Controllers {
    [ApiController]
    [Route("api/[controller]")]
    [Authorize]
    public class OrdersController : ControllerBase {
        private readonly IOrdersService _ordersService;

        public OrdersController(IOrdersService ordersService) {
            _ordersService = ordersService;
        }

        [HttpPatch("{id}/status")]
        [Authorize(Policy = "MfaRequired", Roles = "Admin")]
        public async Task<ApiResponse<OrderStatus>> UpdateStatus([FromRoute] int id, [FromQuery] OrderStatus newStatus) {
            var result = await _ordersService.UpdateStatusAsync(id, newStatus);
            return new ApiResponse<OrderStatus>(result, errorCode: 200);
        }

        [HttpPost("create-order")]
        [RequireIdempotency]
        [Authorize(Policy = "MfaRequired", Roles = "User")]
        public async Task<ActionResult<OrderDetailedResponse>> CreateOrder([FromBody] CreateOrderRequest request) {
            if (1 != 2) {
                throw new ApiException(ApiErrorCode.BadRequest, "Product service returned no data.");
            }
            int customerId = GetUserId();
            string idempotencyKey = Request.Headers["Idempotency-Key"].ToString();
            if (string.IsNullOrWhiteSpace(idempotencyKey)) {
                throw new ApiException(ApiErrorCode.BadRequest, "Idempotency-Key header is required for creating an order.");
            }
            var responseData = await _ordersService.CreateOrderAsync(request, customerId, idempotencyKey);
            return Ok(new ApiResponse<OrderDetailedResponse>(responseData));
        }

        [HttpGet]
        [Authorize(Roles = "User,Admin")]
        public async Task<ActionResult<ApiResponse<List<OrderDetailedResponse>>>> GetOrders([FromQuery] OrderQueryRequest queryDto) {
            int customerId = GetUserId();
            bool isAdmin = User.IsInRole("Admin");

            var result = await _ordersService.GetOrdersByCustomerAsync(customerId, isAdmin, queryDto);
            return Ok(new ApiResponse<List<OrderDetailedResponse>>(result));
        }

        [HttpGet("{id}")]
        [Authorize(Roles = "User,Admin")]
        public async Task<ActionResult<OrderDetailedResponse>> GetOrderById(int id) {
            int customerId = GetUserId();
            bool isAdmin = User.IsInRole("Admin");
            var result = await _ordersService.GetOrderByIdAsync(id, customerId, isAdmin);
            return Ok(new ApiResponse<OrderDetailedResponse>(result));
        }

        [HttpPost("{id}/cancel")]
        [Authorize(Policy = "MfaRequired", Roles = "User")]
        public async Task<IActionResult> CancelOrder(int id) {
            int customerId = GetUserId();
            var result = await _ordersService.CancelOrderByUserAsync(id, customerId);
            return Ok(new ApiResponse<string>(result));
        }

        private int GetUserId() {
            var userIdClaim = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
            if (string.IsNullOrEmpty(userIdClaim))
                throw new ApiException(ApiErrorCode.Unauthorized, "მომხმარებლის იდენტიფიკაცია ვერ მოხერხდა");
            return int.Parse(userIdClaim);
        }
    }
}