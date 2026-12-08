using BasisBank.Identity.Api.Data;
using BasisBank.Identity.Api.Entities;
using BasisBank.Identity.Api.Interfaces;
using BasisBank.Identity.Api.Services;
using BasisBank.SharedLib.Api.Filters;
using BasisBank.SharedLib.DTOs;
using BasisBank.SharedLib.Exceptions;
using BasisBank.SharedLib.Logging;
using BasisBank.SharedLib.Middlewares;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi.Models;
using Serilog;
using System.IdentityModel.Tokens.Jwt;
using System.Text;

JwtSecurityTokenHandler.DefaultInboundClaimTypeMap.Clear();
var builder = WebApplication.CreateBuilder(args);
builder.ConfigureSharedSerilog("Identity");
builder.Services.AddHttpContextAccessor();
builder.Host.UseSerilog();
// --- 1. Database & Identity Services ---
builder.Services.AddDbContext<ApplicationDbContext>(options =>
    options.UseSqlServer(builder.Configuration.GetConnectionString("AuthConnection")));

builder.Services.AddIdentity<ApplicationUser, IdentityRole<int>>()
    .AddEntityFrameworkStores<ApplicationDbContext>()
    .AddDefaultTokenProviders();

// --- 2. Auth Configuration (JWT & Policies) ---
var jwtSettings = builder.Configuration.GetSection("Jwt");
var key = Encoding.UTF8.GetBytes(jwtSettings["Key"]!);

builder.Services.AddAuthentication(options => {
    options.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
    options.DefaultChallengeScheme = JwtBearerDefaults.AuthenticationScheme;
})
.AddJwtBearer(options => {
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
                (c.Type == "amr" || c.Type == "http://schemas.microsoft.com/claims/authnmethodsreferences")
                && c.Value == "mfa")));
});

// --- 3. Dependency Injection & Identity Options ---
builder.Services.Configure<DataProtectionTokenProviderOptions>(options => options.TokenLifespan = TimeSpan.FromMinutes(5));

builder.Services.AddScoped<IAuthService, AuthService>();
builder.Services.AddScoped<ITokenService, TokenService>();
builder.Services.AddScoped<IRoleService, RoleService>();
builder.Services.AddScoped<IAccountService, AccountService>();

// --- 4. Controllers & API Behavior ---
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
    c.SwaggerDoc("v1", new OpenApiInfo { Title = "BasisBank Identity API", Version = "v1" });

    c.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme {
        Name = "Authorization",
        Type = SecuritySchemeType.Http,
        Scheme = "Bearer",
        BearerFormat = "JWT",
        In = ParameterLocation.Header,
        Description = "Enter the token like this: {your_token}"
    });

    c.AddSecurityDefinition("X-Secret-Key", new OpenApiSecurityScheme {
        Name = "X-Secret-Key",
        Type = SecuritySchemeType.ApiKey,
        In = ParameterLocation.Header,
        Description = "Enter your ServiceSecretKey."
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

var app = builder.Build();

if (app.Environment.IsDevelopment()) {
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseSecretKeyMiddleware();
app.UseMiddleware<ExceptionMiddleware>();
app.UseHttpsRedirection();

app.UseAuthentication();
app.UseMiddleware<RequestResponseLoggingMiddleware>(3, "BasisBank.Identity.Api", "Identity");

app.UseAuthorization();
app.MapControllers();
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
    using (var scope = app.Services.CreateScope()) {
        var logger = scope.ServiceProvider.GetRequiredService<ILogger<Program>>();
        var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<int>>>();

        string[] roles = new[] { "Admin", "User" };
        foreach (var role in roles) {
            if (!await roleManager.RoleExistsAsync(role)) {
                var createRoleResult = await roleManager.CreateAsync(new IdentityRole<int>(role));
                if (!createRoleResult.Succeeded) {
                    logger.LogError("Failed to create role {Role}: {Errors}", role,
                        string.Join(", ", createRoleResult.Errors.Select(e => e.Description)));
                }
                else {
                    logger.LogInformation("Created role {Role}", role);
                }
            }
            else {
                logger.LogInformation("Role {Role} already exists", role);
            }
        }
    }
}

app.Run();

public partial class Program { }
