using BasisBank.Orders.Api.Entities;

namespace BasisBank.Orders.Api.Interfaces {
    public interface IOrdersService {
        Task<string> CancelAsync(Order order);
        Task<bool> RestoreStockAsync(Order order);
        Task<bool> DecreaseStockAsync(Order order);
        Task RollbackStockAsync(List<OrderItem> items, HttpClient client);
    }
}
