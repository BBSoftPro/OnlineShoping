using BasisBank.SharedLib.Middlewares;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;

namespace BasisBank.SharedLib.Extensions {
    public static class SharedMiddlewareExtensions {
        // Call from Program.cs: builder.Services.AddSharedMiddlewares();
        public static IServiceCollection AddSharedMiddlewares(this IServiceCollection services) {
            // If you later add DI dependencies for the middlewares, register them here.
            return services;
        }

        // Call from Program.cs after building app: app.UseSharedMiddlewares();
        public static WebApplication UseSharedMiddlewares(this WebApplication app) {
            // Exception middleware should run early in the pipeline
            app.UseMiddleware<ExceptionMiddleware>();

            // Logging middleware captures both request & response
            app.UseMiddleware<RequestResponseLoggingMiddleware>();

            return app;
        }
    }
}
