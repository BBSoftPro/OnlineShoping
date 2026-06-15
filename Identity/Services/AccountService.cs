using BasisBank.Identity.Api.DTOs.Responses;
using BasisBank.Identity.Api.Entities;
using BasisBank.Identity.Api.Interfaces;
using BasisBank.SharedLib.Exceptions;
using Microsoft.AspNetCore.Identity;
using System.Security.Claims;

public class AccountService : IAccountService {
    private readonly UserManager<ApplicationUser> _userManager;

    public AccountService(UserManager<ApplicationUser> userManager) {
        _userManager = userManager;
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
}