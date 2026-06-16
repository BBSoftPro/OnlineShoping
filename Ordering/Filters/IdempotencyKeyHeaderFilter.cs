using BasisBank.SharedLib.Filters;
using Microsoft.OpenApi.Models;
using Swashbuckle.AspNetCore.SwaggerGen;
using System.Reflection;

namespace BasisBank.Orders.Api.Filters {
    public class IdempotencyKeyHeaderFilter : IOperationFilter {
        public void Apply(OpenApiOperation operation, OperationFilterContext context) {
            var hasAttribute = context.MethodInfo.GetCustomAttribute<RequireIdempotencyAttribute>() != null;

            if (hasAttribute) {
                operation.Parameters ??= new List<OpenApiParameter>();

                operation.Parameters.Add(new OpenApiParameter {
                    Name = "Idempotency-Key",
                    In = ParameterLocation.Header,
                    Required = true,
                    Schema = new OpenApiSchema { Type = "string" },
                    Description = "GUID"
                });
            }
        }
    }
}