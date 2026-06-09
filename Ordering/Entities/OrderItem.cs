namespace BasisBank.Orders.Api.Entities {
    public class OrderItem {
        public int Id { get; set; }
        public int OrderId { get; set; } // Foreign Key შეკვეთაზე
        public int ProductId { get; set; }
        public int Quantity { get; set; }
        public decimal Price { get; set; }
    }
}
