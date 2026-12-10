using BasisBank.Identity.Api.Data;
using BasisBank.Identity.Api.Entities;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace Identity.Tests;

public class MfaSettingsTests : IClassFixture<LoginApiFactory> {
    private readonly LoginApiFactory _factory;
    private readonly HttpClient _client;

    public MfaSettingsTests(LoginApiFactory factory) {
        _factory = factory;
        _client = factory.CreateClient();
        factory.SeedUser();
    }

    private async Task<string> SignInAsync() {
        using var response = await _client.PostAsJsonAsync("/api/auth/login", new {
            userName = LoginApiFactory.UserName,
            password = LoginApiFactory.Password
        });
        response.EnsureSuccessStatusCode();
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return body.RootElement.GetProperty("result").GetProperty("accessToken").GetString()!;
    }

    private Guid CreateVerifiedTicket(string token, string type = "ProfileUpdate", bool expired = false) {
        using var scope = _factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = users.FindByNameAsync(LoginApiFactory.UserName).GetAwaiter().GetResult()!;
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var id = Guid.NewGuid();
        db.AuthTickets.Add(new AuthTicket {
            Id = id,
            UserId = user.Id,
            SourceTokenId = new JwtSecurityTokenHandler().ReadJwtToken(token).Id,
            HashedOtp = "test-verified-code",
            Type = type,
            IsVerified = true,
            CreatedAt = DateTime.UtcNow.AddMinutes(-1),
            ExpiresAt = expired ? DateTime.UtcNow.AddSeconds(-1) : DateTime.UtcNow.AddMinutes(5)
        });
        db.SaveChanges();
        return id;
    }

    private async Task<HttpResponseMessage> SetMfaAsync(string token, bool enable, Guid verificationId) {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/account/mfa-status") {
            Content = JsonContent.Create(new { enable, verificationId })
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return await _client.SendAsync(request);
    }

    [Fact]
    public async Task VerifiedProfileUpdateCode_CanEnableAndDisableMfaOnce() {
        var token = await SignInAsync();
        var enableTicket = CreateVerifiedTicket(token);
        using var enabled = await SetMfaAsync(token, true, enableTicket);
        Assert.Equal(HttpStatusCode.OK, enabled.StatusCode);
        using var enabledBody = JsonDocument.Parse(await enabled.Content.ReadAsStringAsync());
        Assert.True(enabledBody.RootElement.GetProperty("result").GetProperty("isTwoFactorEnabled").GetBoolean());
        using (var scope = _factory.Services.CreateScope()) {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            Assert.DoesNotContain(db.RefreshTokens, refresh => !refresh.IsRevoked && !refresh.IsUsed);
        }

        using var replay = await SetMfaAsync(token, false, enableTicket);
        Assert.NotEqual(HttpStatusCode.OK, replay.StatusCode);

        var disableTicket = CreateVerifiedTicket(token);
        using var disabled = await SetMfaAsync(token, false, disableTicket);
        Assert.Equal(HttpStatusCode.OK, disabled.StatusCode);
        using var disabledBody = JsonDocument.Parse(await disabled.Content.ReadAsStringAsync());
        Assert.False(disabledBody.RootElement.GetProperty("result").GetProperty("isTwoFactorEnabled").GetBoolean());
    }

    [Fact]
    public async Task WrongPurposeOrExpiredCode_CannotChangeMfa() {
        var token = await SignInAsync();
        using var wrongPurpose = await SetMfaAsync(token, true, CreateVerifiedTicket(token, "Login"));
        Assert.NotEqual(HttpStatusCode.OK, wrongPurpose.StatusCode);
        using var expired = await SetMfaAsync(token, true, CreateVerifiedTicket(token, expired: true));
        Assert.NotEqual(HttpStatusCode.OK, expired.StatusCode);
    }

    [Fact]
    public async Task AnonymousCaller_CannotChangeMfa() {
        using var response = await _client.PostAsJsonAsync("/api/account/mfa-status", new {
            enable = true,
            verificationId = Guid.NewGuid()
        });
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }
}
