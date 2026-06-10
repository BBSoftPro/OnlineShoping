using BasisBank.Orders.Api.Entities;

namespace BasisBank.Orders.Api.Interfaces {
    public interface IOrdersService {
        Task<String> CancelAsync(Order order);
    }
}
