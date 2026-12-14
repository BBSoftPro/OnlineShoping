namespace BasisBank.Orders.Api.DTOs.Requests {
    public class UpdateCartRequest {
        public required List<UpdateCartItemRequest> Items { get; set; }
    }

    public class UpdateCartItemRequest {
        public int ProductId { get; set; }
        public int Quantity { get; set; }
    }
}
