namespace BasisBank.Orders.Api.DTOs.Requests {
    public record CreateOrderItemRequest(
        int ProductId,
        int Quantity,
        decimal Price
    );
}
