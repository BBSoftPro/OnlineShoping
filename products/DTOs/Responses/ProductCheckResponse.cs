namespace BasisBank.ProductCatalog.Api.DTOs.Responses {
    public record ProductCheckResponse(
         int ProductId,
         bool IsAvailable,
         decimal CurrentPrice,
         string? Message = null
     );
}
