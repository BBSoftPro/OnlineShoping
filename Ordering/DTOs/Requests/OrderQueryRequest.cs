using BasisBank.Orders.Api.Entities;

namespace BasisBank.Orders.Api.DTOs.Requests {
    public class OrderQueryRequest {
        public OrderStatus? Status { get; set; }
        public int PageNumber { get; set; } = 1;
        public int PageSize { get; set; } = 10;
    }
}
