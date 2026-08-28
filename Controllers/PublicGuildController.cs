using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TodoApi.Data;
using TodoApi.Models;
using TodoApi.Solo;

namespace TodoApi.Controllers;

[ApiController]
[Route("api/public/guilds")]
public class PublicGuildController : ControllerBase
{
    private readonly TodoContext _db;
    private readonly PasswordHasher<Guild> _hasher = new();

    public PublicGuildController(TodoContext db)
    {
        _db = db;
    }

    public class ViewGuildRequest
    {
        public string? Password { get; set; }
    }

    /// POST (not GET) so a password never lands in a URL — server access
    /// logs and browser history would otherwise capture it.
    [HttpPost("{code}/view")]
    public async Task<IActionResult> View(string code, [FromBody] ViewGuildRequest? request, CancellationToken ct)
    {
        var normalized = (code ?? string.Empty).Trim().ToUpperInvariant();
        var guild = await _db.Guilds.FirstOrDefaultAsync(g => g.Code == normalized, ct);
        if (guild == null)
        {
            return NotFound();
        }

        if (guild.PasswordHash != null)
        {
            var result = _hasher.VerifyHashedPassword(
                guild, guild.PasswordHash, request?.Password ?? string.Empty);
            if (result == PasswordVerificationResult.Failed)
            {
                return Ok(new { requiresPassword = true });
            }
        }

        var (memberships, payloads, posts) = await GuildQueries.LoadAsync(_db, guild.Id, ct);
        var (ranking, feed) = GuildViewBuilder.Build(memberships, payloads, posts, currentUserId: null);

        return Ok(new
        {
            requiresPassword = false,
            name = guild.Name,
            memberCount = memberships.Count,
            ranking,
            feed,
        });
    }
}
