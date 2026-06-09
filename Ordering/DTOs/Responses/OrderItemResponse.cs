using BasisBank.Orders.Api.Entities;

namespace BasisBank.Orders.Api.DTOs.Responses {
    public record OrderItemResponse(int ProductId, int Quantity, decimal Price) {
        public static OrderItemResponse FromEntity(OrderItem item) =>
            new(item.ProductId, item.Quantity, item.Price);
    }
}
