using BasisBank.Identity.Api.DTOs.Responses;
using System.Security.Claims;

namespace BasisBank.Identity.Api.Interfaces {
    public interface IAccountService {
        Task<MfaStatusRes> GetMfaStatusAsync(ClaimsPrincipal user);
    }
}
