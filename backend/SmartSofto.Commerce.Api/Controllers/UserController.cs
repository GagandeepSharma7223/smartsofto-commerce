using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SmartSofto.Commerce.Application.DTOs;
using SmartSofto.Commerce.Infrastructure;
using SmartSofto.Commerce.Infrastructure.Identity;
using SmartSofto.Commerce.Application.Interfaces;

namespace SmartSofto.Commerce.Api.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    [Authorize(Roles = "Admin")]
    public class UserController : ControllerBase
    {
        private readonly UserManager<ApplicationUser> _userManager;
        private readonly ApplicationDbContext _db;
        private readonly ICurrentTenantService _tenantService;

        public UserController(
            UserManager<ApplicationUser> userManager,
            ApplicationDbContext db,
            ICurrentTenantService tenantService)
        {
            _userManager = userManager;
            _db = db;
            _tenantService = tenantService;
        }

        [HttpGet]
        public async Task<ActionResult<IEnumerable<UserDto>>> GetUsers()
        {
            var tenantId = _tenantService.TenantId;
            if (!tenantId.HasValue) return Unauthorized("Tenant claim missing.");

            var users = await _userManager.Users
                .Where(u => u.TenantId == tenantId.Value)
                .ToListAsync();

            var userDtos = new List<UserDto>();
            foreach (var user in users)
            {
                var roles = await _userManager.GetRolesAsync(user);
                userDtos.Add(new UserDto
                {
                    Id = user.Id,
                    Username = user.UserName ?? string.Empty,
                    Email = user.Email,
                    Role = roles.FirstOrDefault() ?? "User"
                });
            }

            return Ok(userDtos);
        }

        [HttpGet("{id}")]
        public async Task<ActionResult<UserDto>> GetUser(string id)
        {
            var tenantId = _tenantService.TenantId;
            if (!tenantId.HasValue) return Unauthorized("Tenant claim missing.");

            var user = await _userManager.Users.FirstOrDefaultAsync(u => u.Id == id && u.TenantId == tenantId.Value);
            if (user == null)
            {
                return NotFound();
            }

            return new UserDto
            {
                Id = user.Id,
                Username = user.UserName ?? string.Empty,
                Email = user.Email,
                Role = (await _userManager.GetRolesAsync(user)).FirstOrDefault() ?? "User"
            };
        }

        [HttpPost]
        public async Task<ActionResult<UserDto>> CreateUser(RegisterRequest request)
        {
            var tenantId = _tenantService.TenantId;
            if (!tenantId.HasValue) return Unauthorized("Tenant claim missing.");
            if (request.TenantId is int requestedTenant && requestedTenant != tenantId.Value) return Forbid();
            var role = request.Role ?? "User";
            if (role is not ("Admin" or "User")) return BadRequest("Invalid role.");

            if (await _userManager.FindByEmailAsync(request.Email) != null)
            {
                return BadRequest("Email already exists");
            }

            if (await _userManager.FindByNameAsync(request.Username) != null)
            {
                return BadRequest("Username already exists");
            }

            var user = new ApplicationUser
            {
                UserName = request.Username,
                Email = request.Email,
                FirstName = request.FirstName,
                LastName = request.LastName,
                Role = role,
                TenantId = tenantId.Value
            };

            await using var transaction = await _db.Database.BeginTransactionAsync(HttpContext.RequestAborted);
            var result = await _userManager.CreateAsync(user, request.Password);

            if (!result.Succeeded)
            {
                return BadRequest(result.Errors);
            }

            result = await _userManager.AddToRoleAsync(user, role);
            if (!result.Succeeded) return BadRequest(result.Errors);
            await transaction.CommitAsync(HttpContext.RequestAborted);

            return CreatedAtAction(nameof(GetUser), new { id = user.Id }, new UserDto
            {
                Id = user.Id,
                Username = user.UserName ?? string.Empty,
                Email = user.Email,
                Role = role
            });
        }

        [HttpPut("{id}")]
        public async Task<IActionResult> UpdateUser(string id, RegisterRequest request)
        {
            var tenantId = _tenantService.TenantId;
            if (!tenantId.HasValue) return Unauthorized("Tenant claim missing.");
            if (request.TenantId is int requestedTenant && requestedTenant != tenantId.Value) return Forbid();
            var role = string.IsNullOrEmpty(request.Role) ? null : request.Role;
            if (role is not (null or "Admin" or "User")) return BadRequest("Invalid role.");

            var user = await _userManager.Users.FirstOrDefaultAsync(u => u.Id == id && u.TenantId == tenantId.Value);
            if (user == null)
            {
                return NotFound();
            }

            if (await _userManager.FindByEmailAsync(request.Email) is ApplicationUser existingUser && existingUser.Id != id)
            {
                return BadRequest("Email already exists");
            }

            if (await _userManager.FindByNameAsync(request.Username) is ApplicationUser existingUsername && existingUsername.Id != id)
            {
                return BadRequest("Username already exists");
            }

            if (user.EmailVerifiedAtUtc.HasValue && _userManager.NormalizeEmail(request.Email) != user.NormalizedEmail)
                return BadRequest("This customer must verify a replacement email from their account.");

            await using var transaction = await _db.Database.BeginTransactionAsync(HttpContext.RequestAborted);
            user.UserName = request.Username;
            user.Email = request.Email;
            user.FirstName = request.FirstName;
            user.LastName = request.LastName;
            if (role != null) user.Role = role;
            user.UpdatedAt = DateTime.UtcNow;

            var result = await _userManager.UpdateAsync(user);
            if (!result.Succeeded)
            {
                return BadRequest(result.Errors);
            }

            if (!string.IsNullOrEmpty(request.Password))
            {
                var token = await _userManager.GeneratePasswordResetTokenAsync(user);
                result = await _userManager.ResetPasswordAsync(user, token, request.Password);
                if (!result.Succeeded)
                {
                    return BadRequest(result.Errors);
                }
            }

            if (role != null)
            {
                var currentRoles = await _userManager.GetRolesAsync(user);
                var removedRoles = currentRoles.Where(current => current != role).ToArray();
                var addRole = !currentRoles.Contains(role);
                if (removedRoles.Length > 0)
                {
                    result = await _userManager.RemoveFromRolesAsync(user, removedRoles);
                    if (!result.Succeeded) return BadRequest(result.Errors);
                }
                if (addRole)
                {
                    result = await _userManager.AddToRoleAsync(user, role);
                    if (!result.Succeeded) return BadRequest(result.Errors);
                }
                if (removedRoles.Length > 0 || addRole)
                {
                    result = await _userManager.UpdateSecurityStampAsync(user);
                    if (!result.Succeeded) return BadRequest(result.Errors);
                }
            }

            await transaction.CommitAsync(HttpContext.RequestAborted);
            return NoContent();
        }

        [HttpDelete("{id}")]
        public async Task<IActionResult> DeleteUser(string id)
        {
            var tenantId = _tenantService.TenantId;
            if (!tenantId.HasValue) return Unauthorized("Tenant claim missing.");

            var user = await _userManager.Users.FirstOrDefaultAsync(u => u.Id == id && u.TenantId == tenantId.Value);
            if (user == null)
            {
                return NotFound();
            }

            var result = await _userManager.DeleteAsync(user);
            if (!result.Succeeded)
            {
                return BadRequest(result.Errors);
            }

            return NoContent();
        }
    }
}
