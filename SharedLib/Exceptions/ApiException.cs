namespace BasisBank.SharedLib.Exceptions {
    public class ApiException : Exception {
        public int StatusCode { get; }
        public ApiErrorCode ErrorCode { get; }

        public ApiException(ApiErrorCode errorCode, string message)
            : base(message) {
            ErrorCode = errorCode;
            StatusCode = errorCode switch {
                ApiErrorCode.InvalidCredentials or ApiErrorCode.IncorrectUserOrPassword or
                    ApiErrorCode.Unauthorized or ApiErrorCode.TokenExpired or ApiErrorCode.OtpExpired => 401,
                ApiErrorCode.Forbidden => 403,
                ApiErrorCode.NotFound or ApiErrorCode.ProductNotFound or
                    ApiErrorCode.OrderNotFound or ApiErrorCode.UserNotFound => 404,
                ApiErrorCode.Conflict or ApiErrorCode.CreateOrderconflict or
                    ApiErrorCode.ProductAlreadyRegistered or ApiErrorCode.OrderAlreadyRegistered => 409,
                ApiErrorCode.InternalServerError or ApiErrorCode.RestorStockError => 500,
                _ => 400
            };
        }
    }
}
