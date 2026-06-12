using BasisBank.Orders.Api.DTOs.Requests;
using BasisBank.Orders.Api.DTOs.Responses;
using BasisBank.Orders.Api.Entities;
using BasisBank.Orders.Api.Interfaces;
using BasisBank.SharedLib.DTOs;
using BasisBank.SharedLib.Exceptions;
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
            return new ApiResponse<OrderStatus>(result, httpCode: 200);
        }

        [HttpPost("create-order")]
        [Authorize(Policy = "MfaRequired", Roles = "User")]
        public async Task<ActionResult<OrderDetailedResponse>> CreateOrder([FromBody] CreateOrderRequest request) {
            int customerId = GetUserId();
            var responseData = await _ordersService.CreateOrderAsync(request, customerId);
            return Ok(new ApiResponse<OrderDetailedResponse>(responseData, httpCode: 200));
        }

        [HttpGet]
        [Authorize(Roles = "User,Admin")]
        public async Task<ActionResult<ApiResponse<List<OrderDetailedResponse>>>> GetMyOrders([FromQuery] OrderQueryRequest queryDto) {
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
                throw new ApiException(ApiErrorCode.Unauthorized, "მომხმარებლის იდენტიფიკაცია ვერ მოხერხდა", 401);
            return int.Parse(userIdClaim);
        }
    }
}