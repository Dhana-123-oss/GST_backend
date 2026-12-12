using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using KirubaGST.Infrastructure;
using Microsoft.AspNetCore.Identity;
using Microsoft.IdentityModel.Tokens;

namespace KirubaGST.Api.Auth;

public class TokenService(IConfiguration config, UserManager<ApplicationUser> users)
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromHours(8);

    public async Task<(string Token, DateTime ExpiresAtUtc)> CreateAsync(ApplicationUser user)
    {
        var roles = await users.GetRolesAsync(user);
        var expires = DateTime.UtcNow.Add(Lifetime);

        // Literal JWT claim names. The bearer handler maps them to ClaimTypes on the way in.
        var claims = new List<Claim>
        {
            new("sub", user.Id),
            new("unique_name", user.UserName ?? ""),
            new("fullName", user.FullName),
            new("jti", Guid.NewGuid().ToString())
        };
        claims.AddRange(roles.Select(r => new Claim("role", r)));

        var jwt = config.GetSection("Jwt");
        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwt["Key"]!));
        var token = new JwtSecurityToken(
            issuer: jwt["Issuer"],
            audience: jwt["Audience"],
            claims: claims,
            notBefore: DateTime.UtcNow,
            expires: expires,
            signingCredentials: new SigningCredentials(key, SecurityAlgorithms.HmacSha256));

        return (new JwtSecurityTokenHandler().WriteToken(token), expires);
    }
}
