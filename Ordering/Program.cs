using BasisBank.Orders.Api.Data;
using BasisBank.Orders.Api.Interfaces;
using BasisBank.Orders.Api.Services;
using BasisBank.SharedLib.Api.Filters;
using BasisBank.SharedLib.DTOs;
using BasisBank.SharedLib.Exceptions;
using BasisBank.SharedLib.Middlewares; // შემოგვაქვს საერთო მიდლვეარები
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi.Models;
using Serilog;
using Serilog.Events;
using Serilog.Sinks.MSSqlServer;
using System.Collections.ObjectModel;
using System.Data;
using System.Text;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddHttpContextAccessor();

// ====== 1. SERILOG-ის ბლოკი ORDERS სერვისისთვის ======
var columnOptions = new ColumnOptions();
columnOptions.Store.Clear();
columnOptions.AdditionalColumns = new Collection<SqlColumn>
{
    new SqlColumn { ColumnName = "ApplicationId", DataType = SqlDbType.Int },
    new SqlColumn { ColumnName = "ApplicationName", DataType = SqlDbType.NVarChar, DataLength = 100 },
    new SqlColumn { ColumnName = "ServiceName", DataType = SqlDbType.NVarChar, DataLength = 250 },
    new SqlColumn { ColumnName = "MethodName", DataType = SqlDbType.NVarChar, DataLength = 100 },
    new SqlColumn { ColumnName = "LocalDate", DataType = SqlDbType.Date },
    new SqlColumn { ColumnName = "LocalTime", DataType = SqlDbType.Time },
    new SqlColumn { ColumnName = "IsRequest", DataType = SqlDbType.Bit },
    new SqlColumn { ColumnName = "IsResponse", DataType = SqlDbType.Bit },
    new SqlColumn { ColumnName = "Data", DataType = SqlDbType.NVarChar, DataLength = -1 },
    new SqlColumn { ColumnName = "GroupId", DataType = SqlDbType.UniqueIdentifier }
};

var monitoringConn = builder.Configuration.GetConnectionString("MonitoringConnection")
                     ?? "Server=.;Database=Monitoring_DB;Trusted_Connection=True;TrustServerCertificate=True;";

Log.Logger = new LoggerConfiguration()
    .MinimumLevel.Information()
    .MinimumLevel.Override("Microsoft", LogEventLevel.Warning)
    .Enrich.FromLogContext()
    .Enrich.WithProperty("ApplicationName", "BasisBank.Orders.Api") // აპლიკაციის სახელი
    .Enrich.WithProperty("ServiceName", "Orders")                  // სერვისის სახელი ბაზისთვის
    .WriteTo.Logger(lc => lc
        .Filter.ByIncludingOnly(le => le.Properties.ContainsKey("LogToDb") && le.Properties["LogToDb"].ToString().Trim('"').Equals("True", StringComparison.OrdinalIgnoreCase))
        .WriteTo.MSSqlServer(
            connectionString: monitoringConn,
            sinkOptions: new Serilog.Sinks.MSSqlServer.MSSqlServerSinkOptions { TableName = "ActivityLogs", AutoCreateSqlTable = true },
            columnOptions: columnOptions))
    .WriteTo.Console()
    .CreateLogger();

builder.Host.UseSerilog();
// =======================================================

// 1. ვპოულობთ Connection String-ს appsettings.json-დან
var connectionString = builder.Configuration.GetConnectionString("DefaultConnection");

// 2. დავარეგისტრიროთ OrdersDbContext SQL Server-ის გამოყენებით
builder.Services.AddDbContext<OrdersDbContext>(options =>
    options.UseSqlServer(connectionString));

var jwtSettings = builder.Configuration.GetSection("Jwt");
if (jwtSettings == null) {
    throw new Exception("Jwt settings missing in configuration");
}

var key = Encoding.UTF8.GetBytes(jwtSettings["Key"] ?? throw new Exception("Jwt:Key missing"));

builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options => {
        options.RequireHttpsMetadata = false;
        options.SaveToken = true;
        options.TokenValidationParameters = new TokenValidationParameters {
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(key),
            ValidateIssuer = true,
            ValidIssuer = jwtSettings["Issuer"],
            ValidateAudience = true,
            ValidAudience = jwtSettings["Audience"],
            ValidateLifetime = true,
            ClockSkew = TimeSpan.Zero
        };
        options.Events = new JwtBearerEvents {
            OnChallenge = async context => {
                // ვაუქმებთ .NET-ის სტანდარტულ პასუხს
                context.HandleResponse();

                context.Response.StatusCode = 401;
                context.Response.ContentType = "application/json";

                var apiResponse = new ApiResponse<object?>(
                    result: null,
                    errorCode: (int)ApiErrorCode.Unauthorized,
                    message: "Unauthorized"
                );

                await context.Response.WriteAsJsonAsync(apiResponse);
            },
            OnForbidden = async context => {
                context.Response.StatusCode = 403;
                context.Response.ContentType = "application/json";

                var apiResponse = new ApiResponse<object?>(
                    result: null,
                    errorCode: 403, // ან შესაბამისი კოდი ენუმიდან
                    message: "თქვენ არ გაქვთ ამ მოქმედების შესრულების უფლება (არასაკმარისი როლი)."
                );

                await context.Response.WriteAsJsonAsync(apiResponse);
            }
        };
    });

builder.Services.AddAuthorization(options => {
    options.AddPolicy("MfaRequired", policy =>
        policy.RequireAssertion(context =>
            context.User.HasClaim(c =>
                (c.Type == "amr" || c.Type == "http://schemas.microsoft.com/claims/authnmethodsreferences" || c.Type == "http://schemas.microsoft.com/ws/2008/06/identity/claims/authenticationmethod")
                && string.Equals(c.Value, "mfa", StringComparison.OrdinalIgnoreCase)
            )
        )
    );
});

builder.Services.AddScoped<IOrdersService, OrdersService>();

// --- 4. Controllers & API Behavior ---
builder.Services.AddControllers(options => {
    options.Filters.Add<ApiExceptionFilter>();
})
.AddJsonOptions(options => {
    options.JsonSerializerOptions.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter());
})
.ConfigureApiBehaviorOptions(options => {
    options.InvalidModelStateResponseFactory = context => {
        return new BadRequestObjectResult(new {
            Result = (object?)null,
            ErrorCode = 400,
            Message = "BadRequest"
        });
    };
});

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(c => {
    c.SwaggerDoc("v1", new OpenApiInfo { Title = "Orders API", Version = "v1" });

    c.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme {
        Description = "Enter JWT token. Example: Bearer {token}",
        Name = "Authorization",
        In = ParameterLocation.Header,
        Type = SecuritySchemeType.Http,
        Scheme = "bearer",
        BearerFormat = "JWT"
    });

    c.AddSecurityRequirement(new OpenApiSecurityRequirement {
        {
            new OpenApiSecurityScheme {
                Reference = new OpenApiReference { Type = ReferenceType.SecurityScheme, Id = "Bearer" }
            },
            Array.Empty<string>()
        }
    });
});

// 3. წამოვიღოთ მისამართი appsettings.json-დან
var ProductApiUrl = builder.Configuration.GetSection("ServiceUrls:ProductApi").Value;

if (string.IsNullOrEmpty(ProductApiUrl)) {
    throw new Exception("Product API-ს მისამართი appsettings.json-ში ვერ მოიძებნა!");
}

// 4. დავარეგისტრიროთ კლიენტი ამ მისამართით
builder.Services.AddHttpClient("ProductService", client => {
    client.BaseAddress = new Uri(ProductApiUrl);
});

var app = builder.Build();

// ====== 2. MIDDLEWARES PIPELINE (სწორი თანმიმდევრობა) ======

// 1. ერორ ჰენდლერი ყველაზე თავში
app.UseMiddleware<ExceptionMiddleware>();

// 2. გადამისამართება HTTPS-ზე
app.UseHttpsRedirection();

// 3. ტოკენის წაკითხვა და იუზერის იდენტიფიკაცია
app.UseAuthentication();

// 4. ლოგერი (გადავცემთ პარამეტრებს: Id = 3)
app.UseMiddleware<RequestResponseLoggingMiddleware>(3, "BasisBank.Orders.Api", "Orders");

// 5. ავტორიზაცია და MFA პოლიტიკის შემოწმება
app.UseAuthorization();

// ==========================================================

// OPTIONAL DEBUG: ქლეიმების ბეჭდვა კონსოლში
app.Use(async (ctx, next) => {
    var user = ctx.User;
    if (user?.Identity?.IsAuthenticated == true) {
        var claims = user.Claims.Select(c => $"{c.Type}={c.Value}");
        var authHeader = ctx.Request.Headers["Authorization"].FirstOrDefault() ?? "";
        Console.WriteLine($"[DEBUG] Path={ctx.Request.Path} Authorization='{authHeader}' Claims: {string.Join("; ", claims)}");
    }
    await next();
});

if (app.Environment.IsDevelopment()) {
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.MapControllers();
app.Run();
