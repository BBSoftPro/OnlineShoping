using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace BasisBank.SharedLib.DTOs {
    public class ApiResponse<T> {
        public T? Result { get; set; }
        public int? ErrorCode { get; set; }
        public string? Message { get; set; }

        public ApiResponse(T? result, int? errorCode = null, string? message = null) {
            Result = result;
            ErrorCode = errorCode;
            Message = message;
        }
    }
}
