using BasisBank.SharedLib.Middlewares;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;

namespace BasisBank.SharedLib.Extensions {
    public static class SharedMiddlewareExtensions {
        public static IServiceCollection AddSharedMiddlewares(this IServiceCollection services) {
            return services;
        }

        public static WebApplication UseSharedMiddlewares(this WebApplication app) {
            app.UseMiddleware<ExceptionMiddleware>();
            app.UseMiddleware<RequestResponseLoggingMiddleware>();
            return app;
        }
    }
}
