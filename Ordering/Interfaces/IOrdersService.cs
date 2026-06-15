using BasisBank.Orders.Api.DTOs.Requests;
using BasisBank.Orders.Api.DTOs.Responses;
using BasisBank.Orders.Api.Entities;

namespace BasisBank.Orders.Api.Interfaces {
    public interface IOrdersService {
        Task<OrderStatus> UpdateStatusAsync(int id, OrderStatus newStatus);
        Task<OrderDetailedResponse> CreateOrderAsync(CreateOrderRequest request, int customerId, string idempotencyKey);
        Task<List<OrderDetailedResponse>> GetOrdersByCustomerAsync(int customerId, bool isAdmin, OrderQueryRequest queryDto);
        Task<OrderDetailedResponse> GetOrderByIdAsync(int id, int customerId, bool isAdmin);
        Task<string> CancelOrderByUserAsync(int id, int customerId);
    }
}
