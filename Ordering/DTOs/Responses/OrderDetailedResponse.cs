using BasisBank.Orders.Api.Entities;

namespace BasisBank.Orders.Api.DTOs.Responses {
    public record OrderDetailedResponse(
        int Id,
        int CustomerId,
        decimal TotalPrice,
        DateTime OrderDate,
        string Status,
        List<OrderItemResponse> Items
    ) {
        public static OrderDetailedResponse FromEntity(Order order) =>
            new(
                order.Id,
                order.CustomerId,
                order.TotalPrice,
                order.OrderDate,
                order.Status.ToString(),
                order.Items.Select(OrderItemResponse.FromEntity).ToList()
            );
    }
}
