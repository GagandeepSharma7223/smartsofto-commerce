using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using SmartSofto.Commerce.Application.Settings;
using SmartSofto.Commerce.Infrastructure.Identity;

namespace SmartSofto.Commerce.Infrastructure.Services
{
    public class JwtService
    {
        public const string StaffSessionClaim = "staff_session";
        public const string CustomerSessionClaim = "customer_session";

        public static string HashSecurityStamp(string stamp) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(stamp)));

        public string BindCustomerPassword(string passwordHash) => Convert.ToHexString(HMACSHA256.HashData(
            Encoding.UTF8.GetBytes(_jwtSettings.SecretKey), Encoding.UTF8.GetBytes("customer-session:" + passwordHash)));

        private readonly JwtSettings _jwtSettings;

        public JwtService(IOptions<JwtSettings> jwtSettings)
        {
            _jwtSettings = jwtSettings.Value;
        }

        public string GenerateToken(ApplicationUser user, string? role)
        {
            if (user.UserName == null || user.Email == null)
            {
                throw new InvalidOperationException("User must have a username and email");
            }

            var claims = new List<Claim>
            {
                new Claim(ClaimTypes.NameIdentifier, user.Id),
                new Claim(ClaimTypes.Name, user.UserName),
                new Claim(ClaimTypes.Email, user.Email),
                new Claim("tenant_id", user.TenantId.ToString())
            };

            if (!string.IsNullOrWhiteSpace(role))
            {
                claims.Add(new Claim(ClaimTypes.Role, role));
            }
            if (role == "Admin" && !string.IsNullOrEmpty(user.SecurityStamp))
                claims.Add(new Claim(StaffSessionClaim, HashSecurityStamp(user.SecurityStamp)));
            if (role == "User" && !string.IsNullOrEmpty(user.PasswordHash))
                claims.Add(new Claim(CustomerSessionClaim, BindCustomerPassword(user.PasswordHash)));

            var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(_jwtSettings.SecretKey));
            var creds = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);
            var hours = _jwtSettings.ExpirationInHours > 0 ? _jwtSettings.ExpirationInHours : 8;
            var expires = DateTime.UtcNow.AddHours(hours);

            var token = new JwtSecurityToken(
                _jwtSettings.Issuer,
                _jwtSettings.Audience,
                claims,
                expires: expires,
                signingCredentials: creds
            );

            return new JwtSecurityTokenHandler().WriteToken(token);
        }
    }
}
