using BasisBank.ProductCatalog.Api.Data;
using BasisBank.ProductCatalog.Api.DTOs.Requests;
using BasisBank.ProductCatalog.Api.DTOs.Responses;
using BasisBank.ProductCatalog.Api.Entities;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BasisBank.ProductCatalog.Api.Controllers {
    [ApiController]
    [Route("api/[controller]")]
    public class ProductsController : ControllerBase {
        private readonly CatalogDbContext _context;
        private readonly ILogger<ProductsController> _logger;
        public ProductsController(CatalogDbContext context, ILogger<ProductsController> logger) {
            _context = context;
            _logger = logger;
        }

        [HttpGet]
        [Authorize(Policy = "MfaRequired", Roles = "User,Admin")]
        public async Task<ActionResult<PaginatedProductResponse>> GetProducts(string? name, int page = 1, int pageSize = 10) {
            // 1. პაგინაციის დაზღვევა
            page = page <= 0 ? 1 : page;
            pageSize = pageSize <= 0 ? 10 : pageSize;

            var query = _context.Products.AsQueryable();

            // 2. ფილტრაცია (მხოლოდ აქტიურები და სახელით ძებნა)
            query = query.Where(p => p.IsActive);
            if (!string.IsNullOrEmpty(name)) {
                query = query.Where(p => p.Name.Contains(name));
            }

            // 3. ვითვლით საერთო რაოდენობას (სანამ Skip/Take-ს გავაკეთებთ!)
            var totalCount = await query.CountAsync();

            // 4. ვიღებთ კონკრეტული გვერდის მონაცემებს
            var products = await query
                .OrderBy(p => p.Id)
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .ToListAsync();
            var responseList = products.Select(ProductResponse.FromEntity).ToList();

            var response = new PaginatedProductResponse {
                TotalCount = totalCount,
                Page = page,
                PageSize = pageSize,
                Products = responseList
            };

            return Ok(response);
        }

        [HttpGet("{id}/details")]
        [Authorize(Policy = "MfaRequired", Roles = "User,Admin")]
        public async Task<ActionResult<ProductResponse>> GetProduct(int id) {
            var product = await _context.Products.FindAsync(id);
            if (product == null)
                return NotFound();

            return Ok(ProductResponse.FromEntity(product));
        }

        // Create: Admin only
        [HttpPost("add")]
        [Authorize(Roles = "Admin")]
        public async Task<ActionResult<ProductResponse>> CreateProduct(ProductCreateRequest request) {

            // 1. ვალიდაცია: SKU-ს უნიკალურობა (აუცილებელია!)
            var exists = await _context.Products.AnyAsync(p => p.SKU == request.SKU);
            if (exists) {
                return Conflict(new { message = $"პროდუქტი SKU-თი '{request.SKU}' უკვე არსებობს." });
            }

            // 2. Mapping: Request DTO -> Entity
            var product = new Product {
                Name = request.Name,
                SKU = request.SKU,
                Price = request.Price,
                StockQuantity = request.StockQuantity,
                IsActive = true
            };

            _context.Products.Add(product);
            await _context.SaveChangesAsync();
            // 3. Mapping: Entity -> Response DTO

            var response = ProductResponse.FromEntity(product);

            return CreatedAtAction(nameof(GetProduct), new { id = product.Id }, response);
        }

        // Update: Admin only
        [HttpPut("{id}/update")]
        [Authorize(Roles = "Admin")]
        public async Task<IActionResult> UpdateProduct(int id, ProductUpdateRequest request) {
            if (id != request.Id)
                return BadRequest("ID-ები არ ემთხვევა.");

            // 1. ვპოულობთ არსებულ პროდუქტს ბაზაში
            var existingProduct = await _context.Products.FindAsync(id);
            if (existingProduct == null)
                return NotFound();

            // 2. SKU-ს უნიკალურობის შემოწმება (ჩემს გარდა სხვაზე)
            var skuExists = await _context.Products
                .AnyAsync(p => p.SKU == request.SKU && p.Id != id);

            if (skuExists) {
                return Conflict(new { message = "ეს SKU უკვე გამოყენებულია სხვა პროდუქტის მიერ." });
            }

            existingProduct.SKU = request.SKU;
            existingProduct.Price = request.Price;
            existingProduct.StockQuantity = request.StockQuantity;
            existingProduct.IsActive = request.IsActive;

            try {
                await _context.SaveChangesAsync();
            }
            catch (DbUpdateConcurrencyException) {
                if (!ProductExists(id)) {
                    return NotFound("პროდუქტი ვეღარ მოიძებნა განახლებისას.");
                }
                else {
                    throw;
                }
            }

            return NoContent();
        }

        // Bulk stock check: called by Ordering (User)
        [HttpPost("check-stock-bulk")]
        [Authorize(Roles = "User,Admin")]
        public async Task<ActionResult<List<ProductCheckResponse>>> CheckStockBulk([FromBody] List<ProductCheckRequest> requestedItems) {
            var productIds = requestedItems.Select(x => x.ProductId).ToList();

            // ვიღებთ მხოლოდ ID-ს და ფასს (არ მოგვაქვს აღწერა, სურათები და ა.შ.)
            var products = await _context.Products
                .Where(p => productIds.Contains(p.Id) && p.IsActive)
                .Select(p => new { p.Id, p.Price, p.StockQuantity }) // მონაცემების ოპტიმიზაცია
                .ToListAsync();

            var result = products
                .Where(p => {
                    var requestedQty = requestedItems.First(ri => ri.ProductId == p.Id).Quantity;
                    return p.StockQuantity >= requestedQty;
                })
                .Select(p => new ProductCheckResponse(p.Id, true, p.Price, "OK"))
                .ToList();

            return Ok(result);
        }

        // Increase stock: allow User (Orders service) to restore on cancel
        [HttpPut("{id}/increase-stock")]
        [Authorize(Roles = "User,Admin")]
        public async Task<IActionResult> IncreaseStock(
            int id,
            [FromQuery] int quantity
        ) {

            if (quantity <= 0)
                return BadRequest("რაოდენობა უნდა იყოს 0-ზე მეტი.");

            var product = await _context.Products.FindAsync(id);

            if (product == null)
                return NotFound("პროდუქტი ვერ მოიძებნა.");

            product.StockQuantity += quantity;

            // თუ მარაგი გაჩნდა და პროდუქტი გამორთული იყო, ვააქტიურებთ
            if (product.StockQuantity > 0 && !product.IsActive) {
                product.IsActive = true;
            }

            try {
                await _context.SaveChangesAsync();
            }
            catch (DbUpdateConcurrencyException) {
                if (!ProductExists(id))
                    return NotFound();
                else
                    throw; // აქ შეცდომა ავა გლობალურ ჰენდლერამდე
            }

            return Ok(new {
                message = "მარაგი განახლდა",
                remainingStock = product.StockQuantity
            });
        }

        // Decrease stock: called by Orders on create-order (User)
        [HttpPut("{id}/decrease-stock")]
        [Authorize(Roles = "User,Admin")]
        public async Task<IActionResult> DecreaseStock(int id, [FromQuery] int quantity) {
            if (quantity <= 0) {
                return BadRequest("რაოდენობა უნდა იყოს 0-ზე მეტი.");
            }

            var product = await _context.Products.FindAsync(id);

            // 1. ჯერ ვამოწმებთ არსებობას და სტატუსს
            if (product == null || !product.IsActive) {
                return NotFound("პროდუქტი ვერ მოიძებნა ან არააქტიურია.");
            }

            // 2. აი აქ ჩავსვათ ლოგირება და კონფლიქტის შემოწმება (ჩანაცვლება)
            if (product.StockQuantity < quantity) {
                _logger.LogWarning($"უარი მარაგის შემცირებაზე. პროდუქტი: {id}, მოთხოვნა: {quantity}, ნაშთი: {product.StockQuantity}");
                return Conflict(new { message = $"არასაკმარისი მარაგი. დარჩენილია {product.StockQuantity}." });
            }

            // 3. თუ აქამდე მოვიდა კოდი, ე.ი. მარაგი გვყოფნის და ვამცირებთ
            product.StockQuantity -= quantity;

            // 4. ავტომატური დეაქტივაცია
            if (product.StockQuantity == 0) {
                product.IsActive = false;
                _logger.LogInformation($"პროდუქტი (ID: {id}) ავტომატურად დეაქტიურებულია მარაგის ამოწურვის გამო.");
            }

            try {
                await _context.SaveChangesAsync();
            }
            catch (DbUpdateConcurrencyException) {
                if (!ProductExists(id))
                    return NotFound();
                else
                    throw;
            }

            return Ok(new {
                message = "მარაგი განახლდა",
                remainingStock = product.StockQuantity,
                status = product.IsActive ? "Active" : "Deactivated"
            });
        }
        private bool ProductExists(int id) {
            return _context.Products.Any(e => e.Id == id);
        }
    }
}
