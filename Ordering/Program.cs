using BasisBank.Orders.Api.Data;
using BasisBank.Orders.Api.Filters;
using BasisBank.Orders.Api.Interfaces;
using BasisBank.Orders.Api.Services;
using BasisBank.SharedLib.Api.Filters;
using BasisBank.SharedLib.DTOs;
using BasisBank.SharedLib.Exceptions;
using BasisBank.SharedLib.Middlewares;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi.Models;
using System.Data;
using System.Text;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddHttpContextAccessor();

var connectionString = builder.Configuration.GetConnectionString("DefaultConnection");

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
                    errorCode: (int)ApiErrorCode.Forbidden,
                    message: "Forbidden"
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

builder.Services.AddControllers(options => {
    options.Filters.Add<ApiExceptionFilter>();
    options.Filters.Add<ValidateNotNullAttribute>();
})
.AddJsonOptions(options => {
    options.JsonSerializerOptions.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter());
})
.ConfigureApiBehaviorOptions(options => {
    options.InvalidModelStateResponseFactory = context => {
        return new BadRequestObjectResult(
            new ApiResponse<object?>(
                    result: null,
                    errorCode: (int)ApiErrorCode.BadRequest,
                    message: "BadRequest"
                )
        );
    };
});

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(c => {
    c.SwaggerDoc("v1", new OpenApiInfo { Title = "Orders API", Version = "v1" });


    c.OperationFilter<IdempotencyKeyHeaderFilter>();

    c.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme {
        Description = "Enter JWT token. Example: Bearer {token}",
        Name = "Authorization",
        In = ParameterLocation.Header,
        Type = SecuritySchemeType.Http,
        Scheme = "bearer",
        BearerFormat = "JWT"
    });
    c.AddSecurityDefinition("X-Secret-Key", new OpenApiSecurityScheme {
        Name = "X-Secret-Key",
        Type = SecuritySchemeType.ApiKey,
        In = ParameterLocation.Header,
        Description = "შეიყვანე შენი ServiceSecretKey"
    });

    c.AddSecurityRequirement(new OpenApiSecurityRequirement {
        {
            new OpenApiSecurityScheme { Reference = new OpenApiReference { Type = ReferenceType.SecurityScheme, Id = "Bearer" } },
            new string[] {}
        },
        {
            new OpenApiSecurityScheme { Reference = new OpenApiReference { Type = ReferenceType.SecurityScheme, Id = "X-Secret-Key" } },
            new string[] {}
        }
    });
});

var ProductApiUrl = builder.Configuration.GetSection("ServiceUrls:ProductApi").Value;

if (string.IsNullOrEmpty(ProductApiUrl)) {
    throw new Exception("Product API-ს მისამართი appsettings.json-ში ვერ მოიძებნა!");
}

builder.Services.AddHttpClient("ProductService", (serviceProvider, client) => {
    var config = serviceProvider.GetRequiredService<IConfiguration>();
    var secretKey = config["ServiceSecretKey"];

    client.BaseAddress = new Uri(ProductApiUrl);
    client.DefaultRequestHeaders.Add("X-Secret-Key", secretKey);
});
var app = builder.Build();

app.UseSecretKeyMiddleware();
app.UseMiddleware<ExceptionMiddleware>();
app.UseHttpsRedirection();

app.UseAuthentication();

app.UseMiddleware<RequestResponseLoggingMiddleware>(3, "BasisBank.Orders.Api", "Orders");

app.UseAuthorization();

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
