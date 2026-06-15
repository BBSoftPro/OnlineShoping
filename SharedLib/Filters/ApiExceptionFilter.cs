using BasisBank.SharedLib.DTOs;
using BasisBank.SharedLib.Exceptions;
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
                    errorCode: (int)apiEx.ErrorCode,
                    message: apiEx.Message
                );
            }
            else {
                statusCode = 500;
                var details = context.Exception.ToString();
                apiResponse = new ApiResponse<object?>(
                    result: null,
                    errorCode: 500,
                    message: details
                );
            }

            context.Result = new ObjectResult(apiResponse) { StatusCode = statusCode };
            context.ExceptionHandled = true;
        }
    }
}