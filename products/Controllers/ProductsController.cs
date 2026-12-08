using BasisBank.ProductCatalog.Api.DTOs.Requests;
using BasisBank.ProductCatalog.Api.DTOs.Responses;
using BasisBank.ProductCatalog.Api.Interfaces;
using BasisBank.SharedLib.DTOs;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BasisBank.ProductCatalog.Api.Controllers {
    [ApiController]
    [Route("api/[controller]")]
    public class ProductsController : ControllerBase {
        private readonly IProductsService _productsService;

        public ProductsController(IProductsService productsService) {
            _productsService = productsService;
        }

        [HttpGet]
        [Authorize(Policy = "MfaRequired", Roles = "User,Admin")]
        public async Task<ActionResult<ApiResponse<PaginatedProductResponse>>> GetProducts([FromQuery] string? name, [FromQuery] int page = 1, [FromQuery] int pageSize = 10) {
            var result = await _productsService.GetProductsAsync(name, page, pageSize);
            var response = new ApiResponse<PaginatedProductResponse>(result: result);
            return Ok(response);
        }

        [HttpGet("{id}/details")]
        [Authorize(Policy = "MfaRequired", Roles = "User,Admin")]
        public async Task<ActionResult<ApiResponse<ProductResponse>>> GetProduct(int id) {
            var result = await _productsService.GetProductByIdAsync(id);
            var response = new ApiResponse<ProductResponse>(result: result);
            return Ok(response);
        }

        [HttpPost("add")]
        [Authorize(Roles = "Admin")]
        public async Task<ActionResult<ApiResponse<ProductResponse>>> CreateProduct([FromBody] ProductCreateRequest request) {
            var result = await _productsService.CreateProductAsync(request);
            var response = new ApiResponse<ProductResponse>(result: result);
            return Ok(response);
        }

        [HttpPut("{id}/update")]
        [Authorize(Roles = "Admin")]
        public async Task<ActionResult<ApiResponse<object?>>> UpdateProduct(int id, [FromBody] ProductUpdateRequest request) {
            await _productsService.UpdateProductAsync(id, request);
            var response = new ApiResponse<object?>(result: null);
            return Ok(response);
        }

        [HttpPost("check-stock-bulk")]
        [Authorize(Roles = "User,Admin")]
        public async Task<ActionResult<ApiResponse<List<ProductCheckResponse>>>> CheckStockBulk([FromBody] List<ProductCheckRequest> requestedItems) {
            var result = await _productsService.CheckStockBulkAsync(requestedItems);
            var response = new ApiResponse<List<ProductCheckResponse>>(result: result);
            return Ok(response);
        }

        [HttpPut("{id}/increase-stock")]
        [Authorize(Policy = "InventoryWrite")]
        public async Task<ActionResult<ApiResponse<bool>>> IncreaseStock(int id, [FromQuery] int quantity) {
            await _productsService.IncreaseStockAsync(id, quantity);
            var response = new ApiResponse<bool>(result: true, errorCode: 200);
            return Ok(response);
        }

        [HttpPut("{id}/decrease-stock")]
        [Authorize(Policy = "InventoryWrite")]
        public async Task<ActionResult<ApiResponse<bool>>> DecreaseStock(int id, [FromQuery] int quantity) {
            await _productsService.DecreaseStockAsync(id, quantity);
            var response = new ApiResponse<bool>(result: true, errorCode: 200);
            return Ok(response);
        }
    }
}
