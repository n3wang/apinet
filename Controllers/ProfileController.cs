using System.Security.Claims;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TodoApi.Data;
using TodoApi.Models;

namespace TodoApi.Controllers;

[ApiController]
[Authorize]
[Route("api/profile")]
public class ProfileController : ControllerBase
{
    private static readonly Regex InvalidHandleChars = new("[^a-z0-9-]", RegexOptions.Compiled);

    private readonly TodoContext _db;
    private readonly UserManager<IdentityUser> _users;

    public ProfileController(TodoContext db, UserManager<IdentityUser> users)
    {
        _db = db;
        _users = users;
    }

    [HttpGet("handle")]
    public async Task<IActionResult> GetHandle(CancellationToken ct)
    {
        var userId = UserId();
        if (userId == null)
        {
            return Unauthorized();
        }

        var profile = await _db.PublicProfiles.FindAsync([userId], ct);
        if (profile == null)
        {
            return Ok(new { handle = (string?)null, displayName = (string?)null });
        }

        return Ok(new { handle = profile.Handle, displayName = profile.DisplayName });
    }

    [HttpPut("handle")]
    public async Task<IActionResult> PutHandle([FromBody] SetHandleRequest request, CancellationToken ct)
    {
        var userId = UserId();
        if (userId == null)
        {
            return Unauthorized();
        }

        var handle = NormalizeHandle(request.Handle);
        if (handle.Length < 3 || handle.Length > 32)
        {
            return BadRequest(new { error = "handle must be 3-32 characters (a-z, 0-9, -)" });
        }

        var taken = await _db.PublicProfiles
            .AnyAsync(p => p.Handle == handle && p.UserId != userId, ct);
        if (taken)
        {
            return Conflict(new { error = "handle already taken" });
        }

        var displayName = string.IsNullOrWhiteSpace(request.DisplayName)
            ? handle
            : request.DisplayName.Trim();

        var profile = await _db.PublicProfiles.FindAsync([userId], ct);
        if (profile == null)
        {
            profile = new PublicProfile { UserId = userId };
            _db.PublicProfiles.Add(profile);
        }

        profile.Handle = handle;
        profile.DisplayName = displayName;
        profile.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);

        return Ok(new { handle = profile.Handle, displayName = profile.DisplayName });
    }

    private static string NormalizeHandle(string? raw)
    {
        var lowered = (raw ?? string.Empty).Trim().ToLowerInvariant();
        return InvalidHandleChars.Replace(lowered, "");
    }

    private string? UserId()
    {
        return User.FindFirstValue(ClaimTypes.NameIdentifier)
            ?? User.FindFirstValue("sub");
    }
}

public class SetHandleRequest
{
    public string? Handle { get; set; }
    public string? DisplayName { get; set; }
}
