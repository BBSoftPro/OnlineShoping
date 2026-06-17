using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;

namespace BasisBank.SharedLib.Middlewares {
    internal class SecretKeyMiddleware {
        private readonly RequestDelegate _next;
        private readonly string _secretKey;

        public SecretKeyMiddleware(RequestDelegate next, IConfiguration configuration) {
            _next = next;
            _secretKey = configuration["ServiceSecretKey"];
        }

        public async Task InvokeAsync(HttpContext context) {
            if (context.Request.Path.StartsWithSegments("/swagger")) {
                await _next(context);
                return;
            }

            if (!context.Request.Headers.TryGetValue("X-Secret-Key", out var extractedKey) ||
                extractedKey != _secretKey) {

                context.Response.StatusCode = 403;
                return;
            }

            await _next(context);
        }
    }
}