using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using SmartSofto.Commerce.Api.Services;
using SmartSofto.Commerce.Application.DTOs;
using SmartSofto.Commerce.Infrastructure;
using SmartSofto.Commerce.Infrastructure.Identity;
using SmartSofto.Commerce.Infrastructure.Services;

namespace SmartSofto.Commerce.Api.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    [RequestSizeLimit(16384)]
    public class AuthController : ControllerBase
    {
        private readonly UserManager<ApplicationUser> _userManager;
        private readonly SignInManager<ApplicationUser> _signInManager;
        private readonly JwtService _jwtService;
        private readonly PasswordRecovery _passwordRecovery;
        private readonly ApplicationDbContext _db;

        public AuthController(
            UserManager<ApplicationUser> userManager,
            SignInManager<ApplicationUser> signInManager,
            JwtService jwtService,
            PasswordRecovery passwordRecovery,
            ApplicationDbContext db)
        {
            _userManager = userManager;
            _signInManager = signInManager;
            _jwtService = jwtService;
            _passwordRecovery = passwordRecovery;
            _db = db;
        }

        [HttpPost("register")]
        [EnableRateLimiting(ContactVerificationRateLimits.RegistrationPolicy)]
        public async Task<ActionResult<LoginResponse>> Register(RegisterRequest request)
        {
            if (await _userManager.FindByEmailAsync(request.Email) != null || await _userManager.FindByNameAsync(request.Username) != null)
                return Conflict("An account could not be created with those details.");

            var user = new ApplicationUser
            {
                UserName = request.Username,
                Email = request.Email,
                FirstName = request.FirstName,
                LastName = request.LastName,
                TenantId = 1
            };

            await using var transaction = await _db.Database.BeginTransactionAsync(HttpContext.RequestAborted);
            IdentityResult result;
            try
            {
                result = await _userManager.CreateAsync(user, request.Password);
            }
            catch (DbUpdateException ex) when (ex.InnerException is PostgresException
                { SqlState: PostgresErrorCodes.UniqueViolation })
            {
                return Conflict("An account could not be created with those details.");
            }

            if (!result.Succeeded)
            {
                return BadRequest(result.Errors);
            }

            const string role = "User";
            if (!(await _userManager.AddToRoleAsync(user, role)).Succeeded)
                return StatusCode(503, "Registration could not be completed.");
            await transaction.CommitAsync(HttpContext.RequestAborted);
            var token = _jwtService.GenerateToken(user, role);

            return new LoginResponse
            {
                Token = token,
                User = new UserDto
                {
                    Id = user.Id,
                    Username = user.UserName ?? string.Empty,
                    Email = user.Email,
                    Role = role
                }
            };
        }

        [HttpPost("login")]
        [EnableRateLimiting(LegacyLoginRateLimitPolicy.Name)]
        public async Task<ActionResult<LoginResponse>> Login(LoginRequest request)
        {
            var user = await _userManager.FindByNameAsync(request.Username);

            if (user is not { IsActive: true } || !await _db.Tenants.AnyAsync(t => t.Id == user.TenantId && t.IsActive))
            {
                return Unauthorized("Invalid username or password");
            }

            if (!await _userManager.GetLockoutEnabledAsync(user)
                && !(await _userManager.SetLockoutEnabledAsync(user, true)).Succeeded)
                return Unauthorized("Invalid username or password");

            var result = await _signInManager.CheckPasswordSignInAsync(user, request.Password, lockoutOnFailure: true);

            if (!result.Succeeded)
            {
                return Unauthorized("Invalid username or password");
            }

            var roles = await _userManager.GetRolesAsync(user);
            var roleName = roles.Contains("Admin") ? "Admin" : roles.Contains("User") ? "User" : null;
            if (roleName == null || (roleName == "Admin" && string.IsNullOrEmpty(user.SecurityStamp)))
                return Unauthorized("Invalid username or password");
            var token = _jwtService.GenerateToken(user, roleName);

            return new LoginResponse
            {
                Token = token,
                User = new UserDto
                {
                    Id = user.Id,
                    Username = user.UserName ?? string.Empty,
                    Email = user.Email,
                    Role = roleName
                }
            };
        }

        [HttpPost("forgot-password")]
        [EnableRateLimiting(PasswordRecovery.RequestPolicy)]
        public IActionResult ForgotPassword([FromBody] ForgotPasswordDto request)
        {
            if (!string.IsNullOrWhiteSpace(request.Email))
                _passwordRecovery.Enqueue(request.Email.Trim());

            return Ok(new { message = "If the account exists, a reset link has been sent." });
        }

        [HttpPost("reset-password")]
        [EnableRateLimiting(PasswordRecovery.ResetPolicy)]
        public async Task<IActionResult> ResetPassword([FromBody] ResetPasswordDto request)
        {
            if (string.IsNullOrWhiteSpace(request.Email) ||
                string.IsNullOrWhiteSpace(request.Token) ||
                string.IsNullOrWhiteSpace(request.NewPassword))
            {
                return BadRequest(new { message = "Email, token, and newPassword are required." });
            }

            var user = await _userManager.FindByEmailAsync(request.Email.Trim());
            if (user == null || !user.IsActive)
            {
                return BadRequest(new { message = "Invalid reset request." });
            }

            // The storefront already decodes the token when it reads the URL query.
            var result = await _userManager.ResetPasswordAsync(user, request.Token, request.NewPassword);
            if (!result.Succeeded)
            {
                if (result.Errors.Any(e => e.Code is nameof(IdentityErrorDescriber.InvalidToken) or nameof(IdentityErrorDescriber.ConcurrencyFailure)))
                    return BadRequest(new { message = "Invalid reset request." });

                var errors = result.Errors.Select(e => e.Description).ToList();
                return BadRequest(new { message = "Password reset failed.", errors });
            }

            return Ok(new { message = "Password reset successful." });
        }

        [HttpPost("logout")]
        public IActionResult Logout()
        {
            return Ok(new { message = "Logout successful" });
        }
    }
}
