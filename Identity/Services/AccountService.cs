using BasisBank.Identity.Api.DTOs.Responses;
using BasisBank.Identity.Api.Entities;
using BasisBank.Identity.Api.DTOs.Requests;
using BasisBank.Identity.Api.Data;
using BasisBank.Identity.Api.Enums;
using BasisBank.Identity.Api.Interfaces;
using BasisBank.SharedLib.Exceptions;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;

public class AccountService : IAccountService {
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly ApplicationDbContext _context;

    public AccountService(UserManager<ApplicationUser> userManager, ApplicationDbContext context) {
        _userManager = userManager;
        _context = context;
    }

    public async Task<MfaStatusRes> GetMfaStatusAsync(ClaimsPrincipal userPrincipal) {
        var user = await _userManager.GetUserAsync(userPrincipal);

        if (user == null) {
            throw new ApiException(ApiErrorCode.Unauthorized, "User not found.");
        }

        return new MfaStatusRes {
            IsTwoFactorEnabled = user.TwoFactorEnabled
        };
    }

    public async Task<MfaStatusRes> SetMfaStatusAsync(ClaimsPrincipal userPrincipal, MfaToggleReq request) {
        var user = await _userManager.GetUserAsync(userPrincipal);
        var tokenId = userPrincipal.FindFirstValue(JwtRegisteredClaimNames.Jti);
        if (user == null || string.IsNullOrEmpty(tokenId)) {
            throw new ApiException(ApiErrorCode.Unauthorized, "User not found.");
        }

        var ticket = await _context.AuthTickets.FirstOrDefaultAsync(t =>
            t.Id == request.VerificationId &&
            t.UserId == user.Id &&
            t.SourceTokenId == tokenId &&
            t.Type == SendOtpType.ProfileUpdate.ToString() &&
            t.IsVerified &&
            t.ExpiresAt > DateTime.UtcNow);
        if (ticket == null) {
            throw new ApiException(ApiErrorCode.OtpExpired, "Verify a profile update code before changing two-factor authentication.");
        }

        var result = await _userManager.SetTwoFactorEnabledAsync(user, request.Enable);
        if (!result.Succeeded) {
            throw new ApiException(ApiErrorCode.InternalServerError, "Could not update two-factor authentication.");
        }

        var activeRefreshTokens = await _context.RefreshTokens
            .Where(t => t.UserId == user.Id && !t.IsRevoked && !t.IsUsed)
            .ToListAsync();
        foreach (var refreshToken in activeRefreshTokens) {
            refreshToken.IsRevoked = true;
        }
        _context.AuthTickets.Remove(ticket);
        await _context.SaveChangesAsync();
        return new MfaStatusRes { IsTwoFactorEnabled = user.TwoFactorEnabled };
    }
}
