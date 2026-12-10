using BasisBank.Identity.Api.Entities;
using BasisBank.Identity.Api.Interfaces;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;
using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Text.Json;

namespace Identity.Tests;

public class AuthTokenTests : IClassFixture<LoginApiFactory> {
    private readonly LoginApiFactory _factory;
    private readonly HttpClient _client;

    public AuthTokenTests(LoginApiFactory factory) {
        _factory = factory;
        _client = factory.CreateClient();
        factory.SeedUser();
        factory.SeedAdmin();
    }

    private async Task<string> TokenForAsync(string userName, string role, bool mfa) {
        using var scope = _factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var tokenService = scope.ServiceProvider.GetRequiredService<ITokenService>();
        var user = await users.FindByNameAsync(userName);
        Assert.NotNull(user);
        return tokenService.CreateToken(user, new[] { role }, mfa);
    }

    private async Task<HttpResponseMessage> GetRolesAsync(string? token, string? secret = LoginApiFactory.SecretKey) {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/roles");
        if (secret != null) request.Headers.Add("X-Secret-Key", secret);
        if (token != null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return await _client.SendAsync(request);
    }

    private static string SignedToken(string issuer, string audience, string signingKey, DateTime expires) {
        var token = new JwtSecurityToken(
            issuer: issuer,
            audience: audience,
            claims: new[] { new Claim(ClaimTypes.Role, "Admin"), new Claim("amr", "mfa") },
            notBefore: expires.AddMinutes(-5),
            expires: expires,
            signingCredentials: new SigningCredentials(
                new SymmetricSecurityKey(Encoding.UTF8.GetBytes(signingKey)), SecurityAlgorithms.HmacSha256));
        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    [Fact]
    public async Task AdminWithMfa_CanAccessProtectedRolesEndpoint() {
        var token = await TokenForAsync(LoginApiFactory.AdminName, "Admin", true);
        using var response = await GetRolesAsync(token);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task NoToken_IsUnauthorized() {
        using var response = await GetRolesAsync(null);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task PasswordLoginToken_CanAccessUserEndpoint() {
        using var login = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login") {
            Content = JsonContent.Create(new { userName = LoginApiFactory.UserName, password = LoginApiFactory.Password })
        };
        login.Headers.Add("X-Secret-Key", LoginApiFactory.SecretKey);
        using var loginResponse = await _client.SendAsync(login);
        Assert.Equal(HttpStatusCode.OK, loginResponse.StatusCode);
        using var json = JsonDocument.Parse(await loginResponse.Content.ReadAsStringAsync());
        var token = json.RootElement.GetProperty("result").GetProperty("accessToken").GetString();
        Assert.NotNull(token);

        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/account/mfa-status");
        request.Headers.Add("X-Secret-Key", LoginApiFactory.SecretKey);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await _client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task MalformedToken_IsUnauthorized() {
        using var response = await GetRolesAsync("not-a-jwt");
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task ForgedSignature_IsUnauthorized() {
        var token = SignedToken(_factory.JwtIssuer, _factory.JwtAudience,
            "different-signing-key-with-enough-characters", DateTime.UtcNow.AddMinutes(5));
        using var response = await GetRolesAsync(token);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task ExpiredToken_IsUnauthorized() {
        var token = SignedToken(_factory.JwtIssuer, _factory.JwtAudience,
            _factory.JwtKey, DateTime.UtcNow.AddMinutes(-1));
        using var response = await GetRolesAsync(token);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WrongIssuerOrAudience_IsUnauthorized(bool wrongIssuer) {
        var issuer = wrongIssuer ? "OtherIssuer" : _factory.JwtIssuer;
        var audience = wrongIssuer ? _factory.JwtAudience : "OtherAudience";
        var token = SignedToken(issuer, audience, _factory.JwtKey, DateTime.UtcNow.AddMinutes(5));
        using var response = await GetRolesAsync(token);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task UserRole_CannotAccessAdminEndpoint() {
        var token = await TokenForAsync(LoginApiFactory.UserName, "User", true);
        using var response = await GetRolesAsync(token);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task MfaAdminPasswordLogin_CannotAccessMfaEndpoint() {
        using var login = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login") {
            Content = JsonContent.Create(new { userName = LoginApiFactory.AdminName, password = LoginApiFactory.Password })
        };
        login.Headers.Add("X-Secret-Key", LoginApiFactory.SecretKey);
        using var loginResponse = await _client.SendAsync(login);
        Assert.Equal(HttpStatusCode.OK, loginResponse.StatusCode);
        using var json = JsonDocument.Parse(await loginResponse.Content.ReadAsStringAsync());
        var result = json.RootElement.GetProperty("result");
        Assert.True(result.GetProperty("requiresMfa").GetBoolean());
        Assert.Equal(JsonValueKind.Null, result.GetProperty("refreshToken").ValueKind);
        var token = result.GetProperty("accessToken").GetString();
        Assert.NotNull(token);
        Assert.Contains(new JwtSecurityTokenHandler().ReadJwtToken(token).Claims,
            claim => claim.Type == "amr" && claim.Value == "pwd");

        using var response = await GetRolesAsync(token);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task ValidTokenWithoutServiceKey_CanAccessCustomerEndpoint() {
        var token = await TokenForAsync(LoginApiFactory.AdminName, "Admin", true);
        using var response = await GetRolesAsync(token, null);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }
}
