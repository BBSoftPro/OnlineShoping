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

                int statusCode = StatusCodes.Status500InternalServerError;
                ApiErrorCode errorCode = ApiErrorCode.InternalServerError;
                string message = "Unexpected System error.";

                if (ex is ApiException apiEx) {
                    errorCode = apiEx.ErrorCode;
                    message = apiEx.Message;

                    statusCode = apiEx.ErrorCode switch {
                        ApiErrorCode.NotFound => StatusCodes.Status404NotFound,
                        ApiErrorCode.Unauthorized => StatusCodes.Status401Unauthorized,
                        ApiErrorCode.ValidationError => StatusCodes.Status400BadRequest,
                        ApiErrorCode.BadRequest => StatusCodes.Status400BadRequest,
                        ApiErrorCode.Conflict => StatusCodes.Status409Conflict,

                        _ => StatusCodes.Status400BadRequest
                    };
                }

                context.Response.StatusCode = statusCode;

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