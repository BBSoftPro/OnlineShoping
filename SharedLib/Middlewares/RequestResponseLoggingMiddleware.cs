using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Serilog.Context;
using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;

namespace BasisBank.SharedLib.Middlewares {
    public class RequestResponseLoggingMiddleware {
        private readonly RequestDelegate _next;
        private readonly ILogger<RequestResponseLoggingMiddleware> _logger;

        // სერვისის პარამეტრები, რომლებსაც კონსტრუქტორით წამოვიღებთ
        private readonly int _applicationId;
        private readonly string _applicationName;
        private readonly string _serviceName;

        private const int MaxDataLength = 4096;
        private static readonly string[] SensitiveKeys = new[] {
            "password", "pass", "pwd", "newPassword", "token", "refreshToken", "creditCard", "cardNumber", "cvv"
        };

        // .NET-ი ამ კონსტრუქტორს გამოიყენებს და ხელით გადაცემულ პარამეტრებსაც დასვამს
        public RequestResponseLoggingMiddleware(
            RequestDelegate next,
            ILogger<RequestResponseLoggingMiddleware> logger,
            int applicationId,
            string applicationName,
            string serviceName) {
            _next = next;
            _logger = logger;
            _applicationId = applicationId;
            _applicationName = applicationName;
            _serviceName = serviceName;
        }

        // აქ გვაქვს მხოლოდ ერთი სუფთა InvokeAsync მეთოდი!
        public async Task InvokeAsync(HttpContext context) {
            var path = context.Request.Path.Value ?? string.Empty;

            // გამოვტოვოთ სვაგერი, ფავიკონი და ჰელზჩექები
            if (path.StartsWith("/swagger") || path.StartsWith("/favicon") || path.StartsWith("/health") || path.StartsWith("/metrics")) {
                await _next(context);
                return;
            }

            // GroupId ჰედერიდან (Correlation ID)
            var groupIdHeader = context.Request.Headers["X-Group-Id"].FirstOrDefault()
                                ?? context.Request.Headers["X-Correlation-Id"].FirstOrDefault();

            if (!Guid.TryParse(groupIdHeader, out Guid groupId)) {
                groupId = Guid.NewGuid();
            }

            // 1. რექვესტის ბოდის წაკითხვა
            string requestData = string.Empty;
            try {
                var contentType = context.Request.ContentType ?? string.Empty;
                if (!string.IsNullOrEmpty(contentType) && (contentType.Contains("json") || contentType.Contains("text") || contentType.Contains("form"))) {
                    context.Request.EnableBuffering();
                    using var reader = new StreamReader(context.Request.Body, Encoding.UTF8, leaveOpen: true);
                    var raw = await reader.ReadToEndAsync();
                    context.Request.Body.Position = 0;
                    if (!string.IsNullOrWhiteSpace(raw)) {
                        requestData = SanitizeAndTruncate(raw, MaxDataLength);
                    }
                }
            }
            catch { requestData = string.Empty; }

            // 2. ლოგირება შემოსულ რექვესტზე
            using (LogContext.PushProperty("LogToDb", true))
            using (LogContext.PushProperty("GroupId", groupId))
            using (LogContext.PushProperty("ApplicationId", _applicationId))
            using (LogContext.PushProperty("ApplicationName", _applicationName))
            using (LogContext.PushProperty("ServiceName", _serviceName))
            using (LogContext.PushProperty("MethodName", $"{context.Request.Method} {context.Request.Path}"))
            using (LogContext.PushProperty("LocalDate", DateTime.UtcNow.Date))
            using (LogContext.PushProperty("LocalTime", DateTime.UtcNow.TimeOfDay))
            using (LogContext.PushProperty("IsRequest", true))
            using (LogContext.PushProperty("IsResponse", false))
            using (LogContext.PushProperty("Data", requestData)) {
                _logger.LogInformation("Incoming request {Method} {Path}", context.Request.Method, context.Request.Path);
            }

            // რესპონსის სტრემის გადაჭერა
            var originalBodyStream = context.Response.Body;
            await using var responseBody = new MemoryStream();
            context.Response.Body = responseBody;

            var sw = Stopwatch.StartNew();

            // რექვესტის გატარება ფაიფლაინში
            await _next(context);

            sw.Stop();

            // 3. რესპონსის ბოდის წაკითხვა
            context.Response.Body.Seek(0, SeekOrigin.Begin);
            string responseText = string.Empty;
            try {
                using var sr = new StreamReader(context.Response.Body, Encoding.UTF8, detectEncodingFromByteOrderMarks: false, leaveOpen: true);
                responseText = await sr.ReadToEndAsync();
                context.Response.Body.Position = 0;
                responseText = SanitizeAndTruncate(responseText, MaxDataLength);
            }
            catch { responseText = string.Empty; }

            // 4. ლოგირება გასულ პასუხზე
            using (LogContext.PushProperty("LogToDb", true))
            using (LogContext.PushProperty("GroupId", groupId))
            using (LogContext.PushProperty("ApplicationId", _applicationId))
            using (LogContext.PushProperty("ApplicationName", _applicationName))
            using (LogContext.PushProperty("ServiceName", _serviceName))
            using (LogContext.PushProperty("MethodName", $"{context.Request.Method} {context.Request.Path}"))
            using (LogContext.PushProperty("LocalDate", DateTime.UtcNow.Date))
            using (LogContext.PushProperty("LocalTime", DateTime.UtcNow.TimeOfDay))
            using (LogContext.PushProperty("IsRequest", false))
            using (LogContext.PushProperty("IsResponse", true))
            using (LogContext.PushProperty("Data", responseText)) {
                _logger.LogInformation("Outgoing response {StatusCode} for {Path} in {Elapsed}ms",
                    context.Response.StatusCode, context.Request.Path, sw.ElapsedMilliseconds);
            }

            await responseBody.CopyToAsync(originalBodyStream);
        }

        private static string SanitizeAndTruncate(string raw, int maxLen) {
            try {
                var lowered = raw.ToLowerInvariant();
                foreach (var key in SensitiveKeys) {
                    if (lowered.Contains($"\"{key}\"") || lowered.Contains($"{key}=")) {
                        raw = Regex.Replace(raw, $"(\"{key}\"\\s*:\\s*\")[^\"]*(\")", $"$1[REDACTED]$2", RegexOptions.IgnoreCase);
                        raw = Regex.Replace(raw, $"{key}=([^&\\s]+)", $"{key}=[REDACTED]", RegexOptions.IgnoreCase);
                    }
                }
                if (raw.Length > maxLen)
                    raw = raw.Substring(0, maxLen) + "...";
                return raw;
            }
            catch {
                return "-";
            }
        }
    }
}