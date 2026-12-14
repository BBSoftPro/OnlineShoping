using BasisBank.Orders.Api.DTOs.Requests;
using BasisBank.Orders.Api.DTOs.Responses;
using BasisBank.Orders.Api.Interfaces;
using BasisBank.SharedLib.DTOs;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.Security.Claims;

namespace BasisBank.Orders.Api.Controllers {
    [ApiController]
    [Route("api/[controller]")]
    [Authorize(Roles = "User")]
    public class CartController : ControllerBase {
        private readonly ICartService _cartService;

        public CartController(ICartService cartService) {
            _cartService = cartService;
        }

        [HttpGet]
        public async Task<ActionResult<ApiResponse<List<CartItemResponse>>>> Get() {
            var customerId = GetCustomerId();
            return Ok(new ApiResponse<List<CartItemResponse>>(await _cartService.GetAsync(customerId)));
        }

        [HttpPut]
        public async Task<ActionResult<ApiResponse<List<CartItemResponse>>>> Replace([FromBody] UpdateCartRequest request) {
            var customerId = GetCustomerId();
            return Ok(new ApiResponse<List<CartItemResponse>>(await _cartService.ReplaceAsync(customerId, request)));
        }

        private int GetCustomerId() {
            var claim = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
            if (!int.TryParse(claim, out var customerId)) {
                throw new BasisBank.SharedLib.Exceptions.ApiException(
                    BasisBank.SharedLib.Exceptions.ApiErrorCode.Unauthorized, "Unauthorized");
            }
            return customerId;
        }
    }
}
