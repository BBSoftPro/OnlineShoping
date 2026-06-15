using BasisBank.Identity.Api.DTOs.Responses;
using BasisBank.Identity.Api.Interfaces;
using BasisBank.SharedLib.Exceptions;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using System.Data;

namespace BasisBank.Identity.Api.Services {
    public class RoleService : IRoleService {
        private readonly RoleManager<IdentityRole<int>> _roleManager;

        public RoleService(RoleManager<IdentityRole<int>> roleManager) {
            _roleManager = roleManager;
        }

        public async Task<RolesRes> GetRolesAsync() {
            var roleItems = await _roleManager.Roles
                .Select(r => new RoleItem {
                    RoleId = r.Id,
                    RoleName = r.Name
                })
                .ToListAsync();

            return new RolesRes { Items = roleItems };
        }
        public async Task<RoleRes> CreateRoleAsync(string? roleName) {

            if (string.IsNullOrWhiteSpace(roleName)) {
                throw new ApiException(ApiErrorCode.ValidationError, "Role name required.");
            }

            if (await _roleManager.RoleExistsAsync(roleName)) {
                throw new ApiException(ApiErrorCode.ValidationError, "Role already exists.");
            }

            var identityRole = new IdentityRole<int>(roleName);
            var res = await _roleManager.CreateAsync(identityRole);

            if (!res.Succeeded) {
                var errorDetails = string.Join(", ", res.Errors.Select(e => e.Description));
                throw new ApiException(ApiErrorCode.InternalServerError, $"Failed to create role: {errorDetails}");
            }

            var createdRole = await _roleManager.FindByNameAsync(roleName);

            var roleItems = new RoleItem {
                RoleId = createdRole.Id,
                RoleName = createdRole.Name
            };
            return new RoleRes { Item = roleItems };
        }
    }
}