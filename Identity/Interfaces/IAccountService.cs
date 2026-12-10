using BasisBank.Identity.Api.DTOs.Responses;
using System.Security.Claims;
using BasisBank.Identity.Api.DTOs.Requests;

namespace BasisBank.Identity.Api.Interfaces {
    public interface IAccountService {
        Task<MfaStatusRes> GetMfaStatusAsync(ClaimsPrincipal user);
        Task<MfaStatusRes> SetMfaStatusAsync(ClaimsPrincipal user, MfaToggleReq request);
    }
}
