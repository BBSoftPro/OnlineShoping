using BasisBank.Identity.Api.Data;
using BasisBank.Identity.Api.DTOs.Requests;
using BasisBank.Identity.Api.DTOs.Responses;
using BasisBank.Identity.Api.Entities;
using BasisBank.Identity.Api.Enums;
using BasisBank.Identity.Api.Interfaces;
using BasisBank.SharedLib.Exceptions;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace BasisBank.Identity.Api.Services {
    public partial class AuthService : IAuthService {
        private readonly UserManager<ApplicationUser> _userManager;
        private readonly RoleManager<IdentityRole<int>> _roleManager;
        private readonly ITokenService _tokenService;
        private readonly ApplicationDbContext _context;
        private readonly IConfiguration _configuration;

        [GeneratedRegex(@"^\d{11}$")]
        private static partial Regex IdentificationIdRegex();

        [GeneratedRegex(@"^[a-zA-Z0-9]{9}$")]
        private static partial Regex PassportRegex();

        [GeneratedRegex(@"^[^@\s]+@[^@\s]+\.[^@\s]+$")]
        private static partial Regex EmailRegex();

        [GeneratedRegex(@"^5\d{8}$")]
        private static partial Regex PhoneNumberRegex();

        public AuthService(
            UserManager<ApplicationUser> userManager,
            RoleManager<IdentityRole<int>> roleManager,
            ITokenService tokenService,
            ApplicationDbContext context,
            IConfiguration configuration
        ) {
            _userManager = userManager;
            _roleManager = roleManager;
            _tokenService = tokenService;
            _context = context;
            _configuration = configuration;
        }

        public async Task LogoutAsync(RefreshTokenReq? req) {
            if (req == null || string.IsNullOrEmpty(req.RefreshToken)) {
                return;
            }

            var storedToken = await _context.RefreshTokens
                .FirstOrDefaultAsync(t => t.Token == req.RefreshToken);

            if (storedToken != null) {
                storedToken.IsRevoked = true;
                _context.RefreshTokens.Update(storedToken);
                await _context.SaveChangesAsync();
            }
        }

        public async Task<LoginRes> RefreshTokenAsync(RefreshTokenReq? req) {
            // 1. Validation
            if (req == null || string.IsNullOrEmpty(req.RefreshToken)) {
                throw new ApiException(ApiErrorCode.BadRequest, "BadRequest");
            }

            // 2. Find in database
            var storedToken = await _context.RefreshTokens
                .FirstOrDefaultAsync(t => t.Token == req.RefreshToken);

            // 3. Check token validity
            if (storedToken == null || storedToken.IsUsed || storedToken.IsRevoked || storedToken.ExpiryDate < DateTime.UtcNow) {
                throw new ApiException(ApiErrorCode.TokenExpired, "Session has expired. Please log in again");
            }

            // 4. Retrieve user
            var user = await _userManager.FindByIdAsync(storedToken.UserId.ToString());
            if (user == null) {
                throw new ApiException(ApiErrorCode.UserNotFound, "User not found");
            }

            // 5. Invalidate old token
            storedToken.IsUsed = true;
            _context.RefreshTokens.Update(storedToken);
            await _context.SaveChangesAsync();

            // 6. Generate new token pair
            var roles = await _userManager.GetRolesAsync(user);
            return await GenerateFullAuth(user, roles, true);
        }

        public async Task<AuthRes> RegisterUserAsync(SignUpReq req) {
            var userByName = await _userManager.FindByNameAsync(req.UserName);
            if (userByName != null) {
                throw new ApiException(ApiErrorCode.UsernameAlreadyExists, "Username is already taken");
            }

            // 🛠️ IdentificationId Validation (Exactly 11 digits)
            if (!string.IsNullOrWhiteSpace(req.IdentificationId)) {
                var userByIdId = await _userManager.Users.AnyAsync(u => u.IdentificationId == req.IdentificationId);
                if (userByIdId) {
                    throw new ApiException(ApiErrorCode.IdentificationIdAlreadyExists, "A user with this Identification ID is already registered");
                }
                if (!IdentificationIdRegex().IsMatch(req.IdentificationId)) {
                    throw new ApiException(ApiErrorCode.InvalidIdentificationId, "Identification ID must consist of exactly 11 digits");
                }
            }

            // 🛠️ Passport Validation (Exactly 9 alphanumeric characters)
            if (!string.IsNullOrWhiteSpace(req.Passport)) {
                var userByPassport = await _userManager.Users.AnyAsync(u => u.Passport == req.Passport);
                if (userByPassport) {
                    throw new ApiException(ApiErrorCode.PassportAlreadyExists, "A user with this passport is already registered");
                }
                if (!PassportRegex().IsMatch(req.Passport)) {
                    throw new ApiException(ApiErrorCode.InvalidPassport, "Passport must consist of exactly 9 alphanumeric characters");
                }
            }

            // 🛠️ Email Validation and Uniqueness
            if (!string.IsNullOrWhiteSpace(req.Email)) {
                var emailRegex = @"^[^@\s]+@[^@\s]+\.[^@\s]+$";
                if (!EmailRegex().IsMatch(req.Email)) {
                    throw new ApiException(ApiErrorCode.InvalidEmail, "Invalid email address format");
                }

                var userByEmail = await _userManager.FindByEmailAsync(req.Email);
                if (userByEmail != null) {
                    throw new ApiException(ApiErrorCode.EmailAlreadyExists, "A user with this email address is already registered");
                }
            }

            // 🛠️ Mobile Number Validation (Starts with 5 and is exactly 9 digits)
            if (!string.IsNullOrWhiteSpace(req.PhoneNumber)) {
                var userByPhone = await _userManager.Users.AnyAsync(u => u.PhoneNumber == req.PhoneNumber);
                if (userByPhone) {
                    throw new ApiException(ApiErrorCode.PhoneNumberAlreadyExists, "This mobile number is already in use");
                }
                if (!PhoneNumberRegex().IsMatch(req.PhoneNumber)) {
                    throw new ApiException(ApiErrorCode.InvalidPhoneNumber, "Mobile number must start with 5 and consist of exactly 9 digits");
                }
            }

            // At least one identity document is required
            if (string.IsNullOrWhiteSpace(req.IdentificationId) && string.IsNullOrWhiteSpace(req.Passport)) {
                throw new ApiException(ApiErrorCode.IdentityDocumentRequired, "Either Identification ID or Passport is required");
            }

            var user = new ApplicationUser {
                UserName = req.UserName,
                Email = req.Email,
                FirstName = req.FirstName,
                LastName = req.LastName,
                PhoneNumber = req.PhoneNumber,
                IdentificationId = req.IdentificationId,
                Passport = req.Passport
            };

            var result = await _userManager.CreateAsync(user, req.Password);
            if (!result.Succeeded) {
                throw new ApiException(ApiErrorCode.BadRequest, string.Join(", ", result.Errors.Select(e => e.Description)));
            }

            // Assign default role "User" after registration
            const string defaultRole = "User";
            if (!await _roleManager.RoleExistsAsync(defaultRole)) {
                var roleCreate = await _roleManager.CreateAsync(new IdentityRole<int>(defaultRole));
                if (!roleCreate.Succeeded) {
                    await _userManager.DeleteAsync(user);
                    throw new ApiException(ApiErrorCode.InternalServerError, "Failed to create default system role");
                }
            }

            var addRoleResult = await _userManager.AddToRoleAsync(user, defaultRole);
            if (!addRoleResult.Succeeded) {
                await _userManager.DeleteAsync(user);
                throw new ApiException(ApiErrorCode.InternalServerError, "User created but failed to assign the default role: " + string.Join(", ", addRoleResult.Errors.Select(e => e.Description)));
            }

            return new AuthRes { Success = true, Message = "User registered successfully" };
        }

        public async Task<LoginRes> LoginAsync(SignInReq? signInReq, ClaimsPrincipal? currentUser) {
            if (signInReq == null) {
                throw new ApiException(ApiErrorCode.BadRequest, "Invalid sign-in request");
            }
            ApplicationUser? user;

            if (signInReq.VerificationId.HasValue) {
                var jti = currentUser?.FindFirstValue(JwtRegisteredClaimNames.Jti);
                var userIdClaim = currentUser?.FindFirstValue(ClaimTypes.NameIdentifier) ?? currentUser?.FindFirstValue(JwtRegisteredClaimNames.Sub);

                if (currentUser == null || string.IsNullOrEmpty(jti) || string.IsNullOrEmpty(userIdClaim) || !int.TryParse(userIdClaim, out int userId)) {
                    throw new ApiException(ApiErrorCode.Unauthorized, "Unauthorized");
                }

                var ticket = await _context.AuthTickets.FirstOrDefaultAsync(t =>
                    t.Id == signInReq.VerificationId.Value &&
                    t.SourceTokenId == jti &&
                    t.UserId == userId &&
                    t.Type == SendOtpType.Login.ToString() &&
                    t.IsVerified == true &&
                    t.ExpiresAt > DateTime.UtcNow
                );

                if (ticket == null) {
                    throw new ApiException(ApiErrorCode.TokenExpired, "The verification session is invalid or has expired");
                }
                user = await _userManager.FindByIdAsync(userIdClaim);

                _context.AuthTickets.Remove(ticket);
                await _context.SaveChangesAsync();
            }
            else {
                if (string.IsNullOrEmpty(signInReq.UserName)) {
                    throw new ApiException(ApiErrorCode.ValidationError, "Username is required");
                }

                if (string.IsNullOrEmpty(signInReq.Password)) {
                    throw new ApiException(ApiErrorCode.ValidationError, "Password is required");
                }

                user = await _userManager.FindByNameAsync(signInReq.UserName);

                if (user == null || !await _userManager.CheckPasswordAsync(user, signInReq.Password)) {
                    throw new ApiException(ApiErrorCode.InvalidCredentials, "Incorrect username or password");
                }
            }

            if (user == null) {
                throw new ApiException(ApiErrorCode.Unauthorized, "Unauthorized");
            }

            var roles = await _userManager.GetRolesAsync(user);
            bool isFullyVerified = !user.TwoFactorEnabled || signInReq.VerificationId.HasValue;

            return await GenerateFullAuth(user, roles, isFullyVerified);
        }

        public async Task<OtpRes> SendOtpAsync(SendOtpReq sendOtpReq, ClaimsPrincipal? currentUser) {
            if (!Enum.IsDefined(typeof(SendOtpType), sendOtpReq.Type)) {
                throw new ApiException(ApiErrorCode.BadRequest, "Invalid OTP type provided");
            }

            var jti = currentUser?.FindFirstValue(JwtRegisteredClaimNames.Jti);
            var userIdClaim = currentUser?.FindFirstValue(ClaimTypes.NameIdentifier) ?? currentUser?.FindFirstValue(JwtRegisteredClaimNames.Sub);

            if (currentUser == null || string.IsNullOrEmpty(jti) || string.IsNullOrEmpty(userIdClaim) || !int.TryParse(userIdClaim, out int userId)) {
                throw new ApiException(ApiErrorCode.Unauthorized, "Unauthorized");
            }

            var oldTickets = await _context.AuthTickets
                .Where(t => t.UserId == userId)
                .ToListAsync();

            if (oldTickets.Any()) {
                _context.AuthTickets.RemoveRange(oldTickets);
            }
            var user = await _userManager.FindByIdAsync(userIdClaim);

            if (user == null) {
                throw new ApiException(ApiErrorCode.Unauthorized, "User not found");
            }

            var otpCode = RandomNumberGenerator.GetInt32(100000, 999999);
            var otpId = Guid.NewGuid();

            var secretKey = _configuration["OtpSettings:SecretKey"];
            var rawData = $"{otpCode}|{otpId}|{user.SecurityStamp}";
            using var hmac = new HMACSHA256(System.Text.Encoding.UTF8.GetBytes(secretKey!));
            var hashedOtp = Convert.ToBase64String(hmac.ComputeHash(System.Text.Encoding.UTF8.GetBytes(rawData)));

            var ticket = new AuthTicket {
                Id = otpId,
                SourceTokenId = jti,
                UserId = userId,
                HashedOtp = hashedOtp,
                Type = sendOtpReq.Type.ToString(),
                CreatedAt = DateTime.UtcNow,
                ExpiresAt = DateTime.UtcNow.AddMinutes(2),
                AttemptsCount = 0,
                IsVerified = false
            };

            _context.AuthTickets.Add(ticket);
            await _context.SaveChangesAsync();

            /*
             * ეს არის ლოკალური პროექტის ჭრილში დასაშვები, რეალურ გარემოში მხოლოდ უნდა გაეგზავნოს მომხმარებელს სმს ტელეფონზე.
             * შენიშვნა: არ უნდა მოხდეს ამისა შენახვა არც ცხრილში და არც ლოგებში.
            */
            Console.WriteLine($"SMS SEND TO {user.UserName}: {otpCode}");

            return new OtpRes { OtpId = ticket.Id };
        }

        public async Task<VerifyOtpRes> VerifyOtpAndGetIdAsync(VerifyOtpReq verifyOtpReq, ClaimsPrincipal? currentUser) {
            var jti = currentUser?.FindFirstValue(JwtRegisteredClaimNames.Jti);
            var userIdClaim = currentUser?.FindFirstValue(ClaimTypes.NameIdentifier) ?? currentUser?.FindFirstValue(JwtRegisteredClaimNames.Sub);

            if (currentUser == null || string.IsNullOrEmpty(jti) || string.IsNullOrEmpty(userIdClaim) || !int.TryParse(userIdClaim, out int userId)) {
                throw new ApiException(ApiErrorCode.Unauthorized, "Unauthorized");
            }

            var ticket = await _context.AuthTickets.FirstOrDefaultAsync(t =>
                t.Id == verifyOtpReq.OtpId &&
                t.UserId == userId &&
                t.SourceTokenId == jti);

            if (ticket == null || ticket.IsVerified || ticket.ExpiresAt < DateTime.UtcNow) {
                throw new ApiException(ApiErrorCode.OtpExpired, "The OTP session has expired or is invalid");
            }

            var user = await _userManager.FindByIdAsync(userIdClaim);
            if (user == null) {
                throw new ApiException(ApiErrorCode.UserNotFound, "User associated with this session was not found");
            }

            var secretKey = _configuration["OtpSettings:SecretKey"];
            var rawOtpData = $"{verifyOtpReq.Code}|{verifyOtpReq.OtpId}|{user.SecurityStamp}";

            using var hmac = new HMACSHA256(System.Text.Encoding.UTF8.GetBytes(secretKey!));
            var computedOtpHash = Convert.ToBase64String(hmac.ComputeHash(System.Text.Encoding.UTF8.GetBytes(rawOtpData)));

            if (ticket.HashedOtp != computedOtpHash) {
                ticket.AttemptsCount++;
                await _context.SaveChangesAsync();
                throw new ApiException(ApiErrorCode.InvalidOtp, "Incorrect One-Time Password");
            }

            var verificationId = Guid.NewGuid();
            var rawVerificationData = $"{verificationId}|{user.SecurityStamp}";
            var verificationHash = Convert.ToBase64String(hmac.ComputeHash(System.Text.Encoding.UTF8.GetBytes(rawVerificationData)));

            _context.AuthTickets.Remove(ticket);
            await _context.SaveChangesAsync();

            var verifiedTicket = new AuthTicket {
                Id = verificationId,
                SourceTokenId = ticket.SourceTokenId,
                UserId = userId,
                HashedOtp = verificationHash,
                IsVerified = true,
                CreatedAt = DateTime.UtcNow,
                ExpiresAt = DateTime.UtcNow.AddMinutes(5),
                Type = ticket.Type,
                AttemptsCount = 0
            };

            _context.AuthTickets.Add(verifiedTicket);
            await _context.SaveChangesAsync();

            return new VerifyOtpRes {
                VerificationId = verificationId
            };
        }

        private string GenerateRefreshToken() {
            var randomNumber = new byte[32];
            using var rng = RandomNumberGenerator.Create();
            rng.GetBytes(randomNumber);
            return Convert.ToBase64String(randomNumber);
        }

        private async Task<LoginRes> GenerateFullAuth(ApplicationUser user, IList<string> roles, bool isFullyVerified) {
            var accessToken = _tokenService.CreateToken(user, roles, isFullyVerified);
            string? refreshToken = null;

            if (isFullyVerified) {
                var activeTokens = await _context.RefreshTokens
                    .Where(t => t.UserId == user.Id && !t.IsRevoked && !t.IsUsed)
                    .ToListAsync();

                foreach (var token in activeTokens) {
                    token.IsRevoked = true;
                }
                refreshToken = GenerateRefreshToken();

                var refreshTokenEntity = new RefreshToken {
                    Token = refreshToken,
                    UserId = user.Id,
                    ExpiryDate = DateTime.UtcNow.AddMinutes(10),
                    IsUsed = false,
                    IsRevoked = false
                };

                _context.RefreshTokens.Add(refreshTokenEntity);
                await _context.SaveChangesAsync();
            }

            return new LoginRes {
                AccessToken = accessToken,
                RefreshToken = refreshToken,
                RequiresMfa = user.TwoFactorEnabled && !isFullyVerified,
                UserName = user.UserName
            };
        }

#if DEBUG
        public async Task<string> GenerateDevToken(string userName, string password) {
            var user = await _userManager.FindByNameAsync(userName);
            if (user == null)
                throw new ApiException(ApiErrorCode.IncorrectUserOrPassword, "Incorrect User or Password");

            var isPasswordValid = await _userManager.CheckPasswordAsync(user, password);
            if (!isPasswordValid)
                throw new ApiException(ApiErrorCode.IncorrectUserOrPassword, "Incorrect User or Password");

            var roles = await _userManager.GetRolesAsync(user);
            var token = _tokenService.CreateToken(user, roles, true);

            return token;
        }
#endif
    }
}
