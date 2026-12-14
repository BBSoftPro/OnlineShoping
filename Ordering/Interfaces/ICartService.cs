using BasisBank.Orders.Api.DTOs.Requests;
using BasisBank.Orders.Api.DTOs.Responses;

namespace BasisBank.Orders.Api.Interfaces {
    public interface ICartService {
        Task<List<CartItemResponse>> GetAsync(int customerId);
        Task<List<CartItemResponse>> ReplaceAsync(int customerId, UpdateCartRequest request);
    }
}
