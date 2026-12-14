using BasisBank.Orders.Api.Data;
using BasisBank.Orders.Api.DTOs.Requests;
using BasisBank.Orders.Api.DTOs.Responses;
using BasisBank.Orders.Api.Entities;
using BasisBank.Orders.Api.Interfaces;
using BasisBank.SharedLib.Exceptions;
using Microsoft.EntityFrameworkCore;

namespace BasisBank.Orders.Api.Services {
    public class CartService : ICartService {
        private readonly OrdersDbContext _context;

        public CartService(OrdersDbContext context) {
            _context = context;
        }

        public async Task<List<CartItemResponse>> GetAsync(int customerId) =>
            await _context.CartItems.AsNoTracking()
                .Where(item => item.CustomerId == customerId)
                .OrderBy(item => item.ProductId)
                .Select(item => new CartItemResponse(item.ProductId, item.Quantity))
                .ToListAsync();

        public async Task<List<CartItemResponse>> ReplaceAsync(int customerId, UpdateCartRequest request) {
            if (request.Items.Any(item => item.ProductId <= 0 || item.Quantity is < 1 or > 99) ||
                request.Items.Select(item => item.ProductId).Distinct().Count() != request.Items.Count) {
                throw new ApiException(ApiErrorCode.BadRequest, "Cart items must have unique product IDs and quantities from 1 to 99.");
            }

            await using var transaction = await _context.Database.BeginTransactionAsync();
            var existing = await _context.CartItems.Where(item => item.CustomerId == customerId).ToListAsync();
            _context.CartItems.RemoveRange(existing);
            _context.CartItems.AddRange(request.Items.Select(item => new CartItem {
                CustomerId = customerId,
                ProductId = item.ProductId,
                Quantity = item.Quantity,
                UpdatedAt = DateTime.UtcNow
            }));
            await _context.SaveChangesAsync();
            await transaction.CommitAsync();
            return request.Items.Select(item => new CartItemResponse(item.ProductId, item.Quantity)).ToList();
        }
    }
}
