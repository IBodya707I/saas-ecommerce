using System.Security.Claims;
using Auth.Api.Models;

namespace Auth.Api.Services;

public interface IJwtTokenService
{
    (string Token, DateTime ExpiresAtUtc) GenerateAccessToken(ApplicationUser user, IEnumerable<string> roles);
    RefreshToken GenerateRefreshToken(string userId);
    ClaimsPrincipal? ValidateToken(string token);
}
