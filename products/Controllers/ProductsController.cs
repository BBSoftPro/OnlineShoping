using BasisBank.ProductCatalog.Api.DTOs.Requests;
using BasisBank.ProductCatalog.Api.DTOs.Responses;
using BasisBank.ProductCatalog.Api.Interfaces;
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
        public async Task<ActionResult<PaginatedProductResponse>> GetProducts([FromQuery] string? name, [FromQuery] int page = 1, [FromQuery] int pageSize = 10) {
            var result = await _productsService.GetProductsAsync(name, page, pageSize);
            return Ok(result);
        }

        [HttpGet("{id}/details")]
        [Authorize(Policy = "MfaRequired", Roles = "User,Admin")]
        public async Task<ActionResult<ProductResponse>> GetProduct(int id) {
            var result = await _productsService.GetProductByIdAsync(id);
            return Ok(result);
        }

        [HttpPost("add")]
        [Authorize(Roles = "Admin")]
        public async Task<ActionResult<ProductResponse>> CreateProduct([FromBody] ProductCreateRequest request) {
            var result = await _productsService.CreateProductAsync(request);
            return CreatedAtAction(nameof(GetProduct), new { id = result.Id }, result);
        }

        [HttpPut("{id}/update")]
        [Authorize(Roles = "Admin")]
        public async Task<IActionResult> UpdateProduct(int id, [FromBody] ProductUpdateRequest request) {
            await _productsService.UpdateProductAsync(id, request);
            return NoContent();
        }

        [HttpPost("check-stock-bulk")]
        [Authorize(Roles = "User,Admin")]
        public async Task<ActionResult<List<ProductCheckResponse>>> CheckStockBulk([FromBody] List<ProductCheckRequest> requestedItems) {
            var result = await _productsService.CheckStockBulkAsync(requestedItems);
            return Ok(result);
        }

        [HttpPut("{id}/increase-stock")]
        [Authorize(Roles = "User,Admin")]
        public async Task<IActionResult> IncreaseStock(int id, [FromQuery] int quantity) {
            var result = await _productsService.IncreaseStockAsync(id, quantity);
            return Ok(result);
        }

        [HttpPut("{id}/decrease-stock")]
        [Authorize(Roles = "User,Admin")]
        public async Task<IActionResult> DecreaseStock(int id, [FromQuery] int quantity) {
            var result = await _productsService.DecreaseStockAsync(id, quantity);
            return Ok(result);
        }
    }
}