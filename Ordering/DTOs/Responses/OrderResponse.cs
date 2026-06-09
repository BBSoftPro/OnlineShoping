namespace BasisBank.Orders.Api.DTOs.Responses {
    public class OrderResponse {
        public int Id { get; set; }
        public string CustomerName { get; set; }
        public decimal TotalPrice { get; set; }
        public DateTime OrderDate { get; set; }
        public string Message { get; set; }
    }
}
