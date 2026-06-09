namespace BasisBank.Orders.Api.DTOs.Requests {
    public record CreateOrderRequest(
        List<CreateOrderItemRequest> Items
    );
}
