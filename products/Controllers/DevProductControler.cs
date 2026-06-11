using BasisBank.ProductCatalog.Api.Data;
using BasisBank.ProductCatalog.Api.DTOs.Requests;
using BasisBank.ProductCatalog.Api.DTOs.Responses;
using BasisBank.ProductCatalog.Api.Entities;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BasisBank.ProductCatalog.Api.Controllers;

[ApiController]
[Route("api/dev")]
public class DevProductController : ControllerBase {
    private readonly CatalogDbContext _context;
    private readonly ILogger<DevProductController> _logger;

    public DevProductController(CatalogDbContext context, ILogger<DevProductController> logger) {
        _context = context;
        _logger = logger;
    }

    [HttpPost("addList")]
    public async Task<ActionResult<List<ProductResponse>>> CreateProducts(List<ProductCreateRequest> requests) {
        if (requests == null || !requests.Any()) {
            return BadRequest(new { message = "პროდუქტების სია ცარიელია." });
        }

        var incomingSkus = requests.Select(r => r.SKU).ToList();

        var existingSkus = await _context.Products
            .Where(p => incomingSkus.Contains(p.SKU))
            .Select(p => p.SKU)
            .ToListAsync();

        if (existingSkus.Any()) {
            return Conflict(new {
                message = "შემდეგი SKU-ს მქონე პროდუქტები უკვე არსებობს ბაზაში",
                duplicates = existingSkus
            });
        }

        var productsToAdd = requests.Select(request => new Product {
            Name = request.Name,
            SKU = request.SKU,
            Price = request.Price,
            StockQuantity = request.StockQuantity,
            IsActive = true
        }).ToList();

        await _context.Products.AddRangeAsync(productsToAdd);
        await _context.SaveChangesAsync();

        var responseList = productsToAdd.Select(ProductResponse.FromEntity).ToList();

        return Ok(responseList);
    }
}