using BasisBank.Identity.Api.DTOs.Responses;
using BasisBank.Identity.Api.Interfaces;
using BasisBank.Identity.Api.DTOs.Requests;
using BasisBank.SharedLib.DTOs;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BasisBank.Identity.Api.Controllers {
    [ApiController]
    [Route("api/[controller]")]
    [Authorize(Roles = "User")]
    public class AccountController : ControllerBase {
        private readonly IAccountService _accountService;

        public AccountController(IAccountService accountService) {
            _accountService = accountService;
        }

        [HttpGet("mfa-status")]
        public async Task<ActionResult<ApiResponse<MfaStatusRes>>> GetMfaStatus() {
            var result = await _accountService.GetMfaStatusAsync(User);
            var response = new ApiResponse<MfaStatusRes>(result, 200, "success");
            return Ok(response);
        }

        [HttpPost("mfa-status")]
        public async Task<ActionResult<ApiResponse<MfaStatusRes>>> SetMfaStatus([FromBody] MfaToggleReq request) {
            var result = await _accountService.SetMfaStatusAsync(User, request);
            return Ok(new ApiResponse<MfaStatusRes>(result, 200, "success"));
        }
    }
}
