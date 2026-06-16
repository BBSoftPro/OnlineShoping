using BasisBank.SharedLib.Exceptions;
using Microsoft.AspNetCore.Mvc.Filters;

public class ValidateNotNullAttribute : ActionFilterAttribute {
    public override void OnActionExecuting(ActionExecutingContext context) {
        foreach (var arg in context.ActionArguments.Values) {
            if (arg == null) {
                throw new ApiException(ApiErrorCode.BadRequest, "BadRequest");
            }
        }
    }
}