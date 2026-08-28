using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using TodoApi.Data;
using TodoApi.Models;

namespace TodoApi.Auth;

public class JwtTokenService
{
    private readonly IConfiguration _config;
    private readonly TodoContext _db;

    public JwtTokenService(IConfiguration config, TodoContext db)
    {
        _config = config;
        _db = db;
    }

    public async Task<AuthResponse> IssueAsync(IdentityUser user, CancellationToken ct = default)
    {
        var key = _config["Jwt:Key"] ?? "dev-only-change-me-please-use-32chars!!";
        var issuer = _config["Jwt:Issuer"] ?? "apinet";
        var audience = _config["Jwt:Audience"] ?? "solo-leveling";
        var minutes = int.TryParse(_config["Jwt:AccessMinutes"], out var m) ? m : 60;
        var expires = DateTime.UtcNow.AddMinutes(minutes);

        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub, user.Id),
            new(ClaimTypes.NameIdentifier, user.Id),
            new(JwtRegisteredClaimNames.Email, user.Email ?? string.Empty),
            new(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString()),
        };

        var creds = new SigningCredentials(
            new SymmetricSecurityKey(Encoding.UTF8.GetBytes(key)),
            SecurityAlgorithms.HmacSha256);

        var jwt = new JwtSecurityToken(
            issuer,
            audience,
            claims,
            expires: expires,
            signingCredentials: creds);

        var access = new JwtSecurityTokenHandler().WriteToken(jwt);
        var refresh = Convert.ToBase64String(RandomNumberGenerator.GetBytes(48));
        var days = int.TryParse(_config["Jwt:RefreshDays"], out var d) ? d : 30;

        _db.RefreshTokens.Add(new RefreshToken
        {
            UserId = user.Id,
            TokenHash = Hash(refresh),
            ExpiresAt = DateTime.UtcNow.AddDays(days),
        });
        await _db.SaveChangesAsync(ct);

        return new AuthResponse
        {
            AccessToken = access,
            RefreshToken = refresh,
            Email = user.Email ?? string.Empty,
            ExpiresAt = expires,
        };
    }

    public async Task<RefreshToken?> FindValidAsync(string refreshToken, CancellationToken ct = default)
    {
        var hash = Hash(refreshToken);
        var row = await _db.RefreshTokens.FirstOrDefaultAsync(t => t.TokenHash == hash, ct);
        if (row == null || row.RevokedAt != null || row.ExpiresAt < DateTime.UtcNow)
        {
            return null;
        }

        return row;
    }

    public async Task RevokeAsync(RefreshToken token, CancellationToken ct = default)
    {
        token.RevokedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);
    }

    public static string Hash(string value)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(value));
        return Convert.ToHexString(bytes);
    }
}
