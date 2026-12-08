using BasisBank.Identity.Api.Data;
using BasisBank.Identity.Api.Entities;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Identity.Tests;

public sealed class LoginApiFactory : WebApplicationFactory<Program> {
    public const string SecretKey = "login-test-secret";
    public const string UserName = "login-test-user";
    public const string Password = "StrongPass1!";
    public const string AdminName = "mfa-admin-test";
    private readonly string _databaseName = $"login-tests-{Guid.NewGuid()}";
    public string JwtKey => Services.GetRequiredService<IConfiguration>()["Jwt:Key"]!;
    public string JwtIssuer => Services.GetRequiredService<IConfiguration>()["Jwt:Issuer"]!;
    public string JwtAudience => Services.GetRequiredService<IConfiguration>()["Jwt:Audience"]!;

    protected override void ConfigureWebHost(IWebHostBuilder builder) {
        builder.UseEnvironment("Testing");
        builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?> {
            ["ServiceSecretKey"] = SecretKey
        }));
        builder.ConfigureTestServices(services => {
            services.RemoveAll<DbContextOptions<ApplicationDbContext>>();
            services.AddDbContext<ApplicationDbContext>(options => options.UseInMemoryDatabase(_databaseName));
            services.AddDataProtection().UseEphemeralDataProtectionProvider();
        });
    }

    public void SeedUser() {
        using var scope = Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        if (users.FindByNameAsync(UserName).GetAwaiter().GetResult() != null) return;
        var result = users.CreateAsync(new ApplicationUser {
            UserName = UserName,
            Email = "login-test@example.test"
        }, Password).GetAwaiter().GetResult();
        Assert.True(result.Succeeded, string.Join("; ", result.Errors.Select(e => e.Description)));
        var roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<int>>>();
        var roleResult = roles.CreateAsync(new IdentityRole<int>("User")).GetAwaiter().GetResult();
        Assert.True(roleResult.Succeeded, string.Join("; ", roleResult.Errors.Select(e => e.Description)));
        var user = users.FindByNameAsync(UserName).GetAwaiter().GetResult()!;
        var assignment = users.AddToRoleAsync(user, "User").GetAwaiter().GetResult();
        Assert.True(assignment.Succeeded, string.Join("; ", assignment.Errors.Select(e => e.Description)));
    }

    public void SeedAdmin() {
        using var scope = Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        if (users.FindByNameAsync(AdminName).GetAwaiter().GetResult() != null) return;
        var roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<int>>>();
        var roleResult = roles.CreateAsync(new IdentityRole<int>("Admin")).GetAwaiter().GetResult();
        Assert.True(roleResult.Succeeded, string.Join("; ", roleResult.Errors.Select(e => e.Description)));
        var userResult = users.CreateAsync(new ApplicationUser {
            UserName = AdminName,
            Email = "mfa-admin@example.test",
            TwoFactorEnabled = true
        }, Password).GetAwaiter().GetResult();
        Assert.True(userResult.Succeeded, string.Join("; ", userResult.Errors.Select(e => e.Description)));
        var admin = users.FindByNameAsync(AdminName).GetAwaiter().GetResult()!;
        var assignment = users.AddToRoleAsync(admin, "Admin").GetAwaiter().GetResult();
        Assert.True(assignment.Succeeded, string.Join("; ", assignment.Errors.Select(e => e.Description)));
    }
}

public class LoginTests : IClassFixture<LoginApiFactory> {
    private readonly HttpClient _client;

    public LoginTests(LoginApiFactory factory) {
        _client = factory.CreateClient();
        factory.SeedUser();
    }

    private async Task<HttpResponseMessage> LoginAsync(string? userName, string? password, string? secretKey = LoginApiFactory.SecretKey) {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login") {
            Content = JsonContent.Create(new { userName, password })
        };
        if (secretKey != null) request.Headers.Add("X-Secret-Key", secretKey);
        return await _client.SendAsync(request);
    }

    [Fact]
    public async Task CorrectCredentials_ReturnAccessAndRefreshTokens() {
        using var response = await LoginAsync(LoginApiFactory.UserName, LoginApiFactory.Password);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var result = json.RootElement.GetProperty("result");
        Assert.False(string.IsNullOrWhiteSpace(result.GetProperty("accessToken").GetString()));
        Assert.False(string.IsNullOrWhiteSpace(result.GetProperty("refreshToken").GetString()));
        Assert.False(result.GetProperty("requiresMfa").GetBoolean());
    }

    [Theory]
    [InlineData(LoginApiFactory.UserName, "WrongPass1!")]
    [InlineData("unknown-user", LoginApiFactory.Password)]
    public async Task InvalidCredentials_ReturnUnauthorizedWithoutTokens(string userName, string password) {
        using var response = await LoginAsync(userName, password);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.DoesNotContain("accessToken", await response.Content.ReadAsStringAsync());
    }

    [Theory]
    [InlineData(null, LoginApiFactory.Password)]
    [InlineData(LoginApiFactory.UserName, null)]
    public async Task MissingCredentials_ReturnBadRequestWithoutTokens(string? userName, string? password) {
        using var response = await LoginAsync(userName, password);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.DoesNotContain("accessToken", await response.Content.ReadAsStringAsync());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("wrong-secret")]
    public async Task MissingOrWrongServiceKey_ReturnForbidden(string? secretKey) {
        using var response = await LoginAsync(LoginApiFactory.UserName, LoginApiFactory.Password, secretKey);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }
}
