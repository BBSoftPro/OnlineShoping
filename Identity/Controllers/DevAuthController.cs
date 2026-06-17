#if DEBUG
using BasisBank.Identity.Api.Interfaces;
using Microsoft.AspNetCore.Mvc;

namespace BasisBank.Identity.Api.Controllers {
    [ApiController]
    [Route("api/dev")]
    public class DevAuthController : ControllerBase {
        private readonly IAuthService _authService;

        public DevAuthController(IAuthService authService) {
            _authService = authService;
        }

        [HttpPost("token")]
        public async Task<IActionResult> GenerateDevToken([FromBody] DevTokenRequest req) {
            if (string.IsNullOrEmpty(req.UserName) || string.IsNullOrEmpty(req.Password))
                return BadRequest("userName and password required");

            try {
                var token = await _authService.GenerateDevToken(req.UserName, req.Password);
                return Ok(new { accessToken = token });
            }
            catch (Exception ex) {
                return BadRequest(new { error = ex.Message });
            }
        }

        public class DevTokenRequest {
            public string UserName { get; set; } = string.Empty;
            public string Password { get; set; } = string.Empty;
        }
    }
}
#endif
