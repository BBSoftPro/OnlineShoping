using System.ComponentModel.DataAnnotations;

namespace BasisBank.Orders.Api.DTOs.Requests {
    public record CreateOrderItemRequest(
        [Required]
        int ProductId,
        [Required]
        int Quantity,
        [Required]
        decimal Price
    );
}
