using BasisBank.Identity.Api.DTOs.Responses;

namespace BasisBank.Identity.Api.Interfaces {
    public interface IRoleService {
        Task<RolesRes> GetRolesAsync();
        Task<RoleRes> CreateRoleAsync(string? roleName);
    }
}
