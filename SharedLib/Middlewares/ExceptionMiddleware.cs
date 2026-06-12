using BasisBank.SharedLib.DTOs;
using BasisBank.SharedLib.Exceptions;
using Microsoft.AspNetCore.Http;

namespace BasisBank.SharedLib.Middlewares {
    public class ExceptionMiddleware {
        private readonly RequestDelegate _next;

        public ExceptionMiddleware(RequestDelegate next) {
            _next = next;
        }

        public async Task InvokeAsync(HttpContext context) {
            try {
                await _next(context);
            }
            catch (Exception ex) {
                if (context.Response.HasStarted)
                    return;

                context.Response.ContentType = "application/json";

                ApiErrorCode errorCode = ApiErrorCode.BadRequest;
                string message = "BadRequest";

                if (ex is ApiException apiEx) {
                    errorCode = apiEx.ErrorCode;
                    message = apiEx.Message;
                }
                else {
                    errorCode = ApiErrorCode.InternalServerError;
                    message = "InternalServerError";
                }

                var apiResponse = new ApiResponse<object?>(
                    result: null,
                    errorCode: (int)errorCode,
                    message: message
                );

                await context.Response.WriteAsJsonAsync(apiResponse);
            }
        }
    }
}