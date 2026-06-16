using Microsoft.AspNetCore.Builder;

namespace BasisBank.SharedLib.Middlewares {
    public static class MiddlewareExtensions {
        public static IApplicationBuilder UseSecretKeyMiddleware(this IApplicationBuilder builder) {
            return builder.UseMiddleware<SecretKeyMiddleware>();
        }
    }
}
