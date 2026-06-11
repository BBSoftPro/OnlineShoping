using BasisBank.SharedLib.Exceptions;
using Microsoft.AspNetCore.Http;

namespace BasisBank.SharedLib.Middlewares {
    public class ExceptionMiddleware {
        private readonly RequestDelegate _next;

        public ExceptionMiddleware(RequestDelegate next) => _next = next;

        public async Task InvokeAsync(HttpContext context) {
            try {
                await _next(context);
            }
            catch (Exception ex) {
                if (context.Response.HasStarted)
                    return;

                context.Response.ContentType = "application/json";

                int statusCode = 400; // default 
                ApiErrorCode errorCode = ApiErrorCode.BadRequest;
                string message = "მოთხოვნა ვერ შესრულდა (Bad Request).";

                // თუ კოდიდან ჩვენი კონკრეტული ApiException ვისროლეთ
                if (ex is ApiException apiEx) {
                    statusCode = apiEx.StatusCode;
                    errorCode = apiEx.ErrorCode;
                    message = apiEx.Message;
                }
                else {
                    // ნამდვილი კრაში (მაგ: NullReference, Database error და ა.შ.)
                    statusCode = 500;
                    errorCode = ApiErrorCode.InternalServerError;
                    message = "სერვერზე დაფიქსირდა შიდა შეცდომა.";
                }

                context.Response.StatusCode = statusCode;

                var response = new {
                    ErrorCode = (int)errorCode,
                    Message = message
                };

                await context.Response.WriteAsJsonAsync(response);
            }
        }
    }
}