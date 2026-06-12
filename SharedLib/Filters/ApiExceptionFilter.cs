using BasisBank.SharedLib.Exceptions;
using BasisBank.SharedLib.DTOs;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace BasisBank.SharedLib.Api.Filters {
    public class ApiExceptionFilter : IExceptionFilter {
        public void OnException(ExceptionContext context) {
            int statusCode;
            ApiResponse<object?> apiResponse;

            if (context.Exception is ApiException apiEx) {
                statusCode = apiEx.StatusCode;

                apiResponse = new ApiResponse<object?>(
                    result: null,
                    httpCode: apiEx.StatusCode,
                    errorCode: (int)apiEx.ErrorCode,
                    message: apiEx.Message
                );
            }
            else {
                statusCode = 500;
                apiResponse = new ApiResponse<object?>(
                    result: null,
                    httpCode: 500,
                    errorCode: (int)ApiErrorCode.InternalServerError,
                    message: "მოხდა გაუთვალისწინებელი შეცდომა."
                );
            }

            context.Result = new ObjectResult(apiResponse) { StatusCode = statusCode };
            context.ExceptionHandled = true;
        }
    }
}