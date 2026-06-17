using Azure.Core;
using BasisBank.ProductCatalog.Api.Data;
using BasisBank.ProductCatalog.Api.DTOs.Requests;
using BasisBank.ProductCatalog.Api.DTOs.Responses;
using BasisBank.ProductCatalog.Api.Entities;
using BasisBank.SharedLib.Exceptions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BasisBank.ProductCatalog.Api.Controllers;

[ApiController]
[Route("api/dev")]
public class DevProductController : ControllerBase {
    private readonly CatalogDbContext _context;

    public DevProductController(CatalogDbContext context) {
        _context = context;
    }

    [HttpPost("addList")]
    public async Task<ActionResult<List<ProductResponse>>> CreateProducts(List<ProductCreateRequest> requests) {
        if (requests == null || !requests.Any()) {
            throw new ApiException(ApiErrorCode.BadRequest, "BadRequest");
        }

        var incomingSkus = requests.Select(r => r.SKU).ToList();

        var existingSkus = await _context.Products
            .Where(p => incomingSkus.Contains(p.SKU))
            .Select(p => p.SKU)
            .ToListAsync();

        if (existingSkus.Any()) throw new ApiException(ApiErrorCode.ProductAlreadyRegistered, $"The Product '{existingSkus}' is already Registried");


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