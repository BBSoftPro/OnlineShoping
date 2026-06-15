using BasisBank.Identity.Api.DTOs.Responses;
using BasisBank.Identity.Api.Interfaces;
using BasisBank.SharedLib.DTOs;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BasisBank.Identity.Api.Controllers {
    [ApiController]
    [Route("api/[controller]")]
    [Authorize(Policy = "MfaRequired", Roles = "Admin")]
    public class RolesController : ControllerBase {
        private readonly IRoleService _roleService;

        public RolesController(IRoleService roleService) {
            _roleService = roleService;
        }

        [HttpGet]
        public async Task<ActionResult<ApiResponse<RolesRes>>> GetRoles() {
            var result = await _roleService.GetRolesAsync();
            var response = new ApiResponse<RolesRes>(result, 200, "Success");
            return Ok(response);
        }

        [HttpPost]
        public async Task<ActionResult<ApiResponse<RoleItem>>> CreateRole([FromBody] string roleName) {
            var createdRole = await _roleService.CreateRoleAsync(roleName);
            var response = new ApiResponse<RoleRes>(createdRole, 201, "success");
            return Ok(response);
        }
    }
}