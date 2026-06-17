using BasisBank.ProductCatalog.Api.Data;
using BasisBank.ProductCatalog.Api.Interfaces;
using BasisBank.ProductCatalog.Api.Services;
using BasisBank.SharedLib.Api.Filters;
using BasisBank.SharedLib.Middlewares;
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

internal class Program {
    private static void Main(string[] args) {
        var builder = WebApplication.CreateBuilder(args);
        builder.Services.AddHttpContextAccessor();

        // ====== 1. სერილოგის და ბაზის სვეტების კონფიგურაცია ======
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

        // წამოვიღოთ მონიტორინგის ბაზის კონექშენი, თუ არ არის - ჩავუწეროთ ფოლბექი
        var monitoringConn = builder.Configuration.GetConnectionString("MonitoringConnection")
                             ?? "Server=.;Database=Monitoring_DB;Trusted_Connection=True;TrustServerCertificate=True;";

        Log.Logger = new LoggerConfiguration()
            .MinimumLevel.Information()
            .MinimumLevel.Override("Microsoft", LogEventLevel.Warning)
            .Enrich.FromLogContext()
            .Enrich.WithProperty("ApplicationName", "BasisBank.ProductCatalog.Api") // აქ იცვლება სახელი!
            .Enrich.WithProperty("ServiceName", "ProductCatalog")                  // აქ იცვლება სერვისი!
            .WriteTo.Logger(lc => lc
                .Filter.ByIncludingOnly(le => le.Properties.ContainsKey("LogToDb") && le.Properties["LogToDb"].ToString().Trim('"').Equals("True", StringComparison.OrdinalIgnoreCase))
                .WriteTo.MSSqlServer(
                    connectionString: monitoringConn,
                    sinkOptions: new Serilog.Sinks.MSSqlServer.MSSqlServerSinkOptions { TableName = "ActivityLogs", AutoCreateSqlTable = true },
                    columnOptions: columnOptions))
            .WriteTo.Console()
            .CreateLogger();

        builder.Host.UseSerilog(); // ვეუბნებით .NET-ს, რომ გამოიყენოს სერილოგი
        // ========================================================

        // 1. წამოვიღოთ Connection String-ი appsettings.json-დან კატალოგისთვის
        var connectionString = builder.Configuration.GetConnectionString("DefaultConnection");

        // 2. დავარეგისტრიროთ DbContext SQL Server-ის გამოყენებით
        builder.Services.AddDbContext<CatalogDbContext>(options =>
            options.UseSqlServer(connectionString));

        // JWT configuration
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
            });
        builder.Services.AddScoped<IProductsService, ProductsService>();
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
                return new BadRequestObjectResult(new {
                    Result = (object?)null,
                    ErrorCode = 400,
                    Message = "BadRequest"
                });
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

        var app = builder.Build();

        app.UseSecretKeyMiddleware();
        app.UseMiddleware<ExceptionMiddleware>();
        app.UseHttpsRedirection();

        app.UseAuthentication();

        // აი ასე გადავცემთ პარამეტრებს! .NET-ი იპოვის სწორ კონსტრუქტორს
        app.UseMiddleware<RequestResponseLoggingMiddleware>(2, "BasisBank.ProductCatalog.Api", "ProductCatalog");

        app.UseAuthorization();
        // ================================================================

        // OPTIONAL DEBUG logging of claims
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
    }
}