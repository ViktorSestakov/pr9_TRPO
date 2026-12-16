using System.Globalization;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using Microsoft.IdentityModel.Tokens;
using pr9_TRPO.Models;

namespace pr9_TRPO.Services;

public sealed class JwtService(SymmetricSecurityKey key)
{
    public const string Issuer = "ExampleApi";
    public const string Audience = "ExampleApiClient";
    public const string RefreshIdClaim = "rt_id";

    public string GenerateJwtToken(User user, int refreshId)
    {
        var now = DateTime.UtcNow;
        var claims = new[]
        {
            new Claim(ClaimTypes.Name, user.Login),
            new Claim(ClaimTypes.Role, user.Role),
            new Claim(ClaimTypes.NameIdentifier, user.Id.ToString(CultureInfo.InvariantCulture)),
            new Claim(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString()),
            // Подписанный номер строки связывает JWT с одной конкретной парой.
            new Claim(RefreshIdClaim, refreshId.ToString(CultureInfo.InvariantCulture))
        };

        var token = new JwtSecurityToken(
            issuer: Issuer,
            audience: Audience,
            claims: claims,
            notBefore: now,
            expires: now.AddSeconds(60),
            signingCredentials: new SigningCredentials(key, SecurityAlgorithms.HmacSha256));
        return new JwtSecurityTokenHandler().WriteToken(token);
    }
}
