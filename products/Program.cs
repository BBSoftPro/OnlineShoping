using BasisBank.ProductCatalog.Api.Data;
using BasisBank.ProductCatalog.Api.Interfaces;
using BasisBank.ProductCatalog.Api.Services;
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

internal class Program {
    private static void Main(string[] args) {
        var builder = WebApplication.CreateBuilder(args);
        builder.Services.AddHttpContextAccessor();

        var connectionString = builder.Configuration.GetConnectionString("DefaultConnection");

        builder.Services.AddDbContext<CatalogDbContext>(options =>
            options.UseSqlServer(connectionString));

        // JWT configuration
        var jwtSettings = builder.Configuration.GetSection("Jwt");
        if (jwtSettings == null) {
            throw new Exception("Jwt settings missing in configuration");
        }

        var key = Encoding.UTF8.GetBytes(jwtSettings["Key"] ?? throw new Exception("Jwt:Key missing"));
        var inventoryKey = Encoding.UTF8.GetBytes(builder.Configuration["InventoryAuth:SigningKey"] ?? jwtSettings["Key"]!);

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
            })
            .AddJwtBearer("InventoryService", options => {
                options.TokenValidationParameters = new TokenValidationParameters {
                    ValidateIssuerSigningKey = true,
                    IssuerSigningKey = new SymmetricSecurityKey(inventoryKey),
                    ValidateIssuer = true,
                    ValidIssuer = "OrderingService",
                    ValidateAudience = true,
                    ValidAudience = "ProductCatalogInventory",
                    ValidateLifetime = true,
                    ClockSkew = TimeSpan.Zero
                };
            });
        builder.Services.AddScoped<IProductsService, ProductsService>();
        builder.Services.AddControllers(options => {
            options.Filters.Add<ApiExceptionFilter>();
            options.Filters.Add<ValidateNotNullAttribute>();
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

        builder.Services.AddAuthorization(options => {
            options.AddPolicy("InventoryWrite", policy =>
                policy.AddAuthenticationSchemes("InventoryService")
                    .RequireAuthenticatedUser()
                    .RequireClaim("scope", "inventory.write"));
            options.AddPolicy("MfaRequired", policy =>
                policy.RequireAssertion(context =>
                    context.User.HasClaim(c =>
                        (c.Type == "amr" || c.Type == "http://schemas.microsoft.com/claims/authnmethodsreferences" || c.Type == "http://schemas.microsoft.com/ws/2008/06/identity/claims/authenticationmethod")
                        && string.Equals(c.Value, "mfa", StringComparison.OrdinalIgnoreCase)
                    )
                )
            );
        });

        builder.Services.AddControllers();
        builder.Services.AddEndpointsApiExplorer();
        builder.Services.AddSwaggerGen(c => {
            c.SwaggerDoc("v1", new OpenApiInfo { Title = "Product Catalog API", Version = "v1" });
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
                Description = "Enter The ServiceSecretKey"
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

        app.UseSecretKeyMiddleware();
        app.UseMiddleware<ExceptionMiddleware>();
        if (!app.Environment.IsDevelopment()) {
            app.UseHttpsRedirection();
        }

        app.UseAuthentication();

        app.UseMiddleware<RequestResponseLoggingMiddleware>(2, "BasisBank.ProductCatalog.Api", "ProductCatalog");

        app.UseAuthorization();


        if (app.Environment.IsDevelopment()) {
            app.UseSwagger();
            app.UseSwaggerUI();
        }

        app.MapControllers();
        app.Run();
    }
}
