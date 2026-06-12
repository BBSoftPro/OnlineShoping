namespace BasisBank.SharedLib.Exceptions {
    public class ApiException : Exception {
        public int StatusCode { get; }
        public ApiErrorCode ErrorCode { get; }

        public ApiException(ApiErrorCode errorCode, string message)
            : base(message) {
            ErrorCode = errorCode;
        }
    }
}
