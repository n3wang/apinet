using System.Security.Claims;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TodoApi.Data;
using TodoApi.Models;
using TodoApi.Solo;

namespace TodoApi.Controllers;

[ApiController]
[Authorize]
[Route("api/guilds")]
public class GuildController : ControllerBase
{
    private const int MaxGuildsPerUser = 3;
    private const string CodeAlphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789"; // no O/0, I/1

    private readonly TodoContext _db;
    private readonly UserManager<IdentityUser> _users;
    private readonly PasswordHasher<Guild> _hasher = new();

    public GuildController(TodoContext db, UserManager<IdentityUser> users)
    {
        _db = db;
        _users = users;
    }

    public class CreateGuildRequest
    {
        public string? Name { get; set; }
        public string? Password { get; set; }
    }

    public class JoinGuildRequest
    {
        public string? Code { get; set; }
        public string? Password { get; set; }
    }

    public class UpdateSharingRequest
    {
        public bool ShareAllProjects { get; set; } = true;
        public List<string>? SharedProjectNames { get; set; }
        public bool ShareFocusSessions { get; set; } = true;
        public bool ShareWorkoutSessions { get; set; } = true;
    }

    public class CreatePostRequest
    {
        public string? Text { get; set; }
    }

    public class SetPasswordRequest
    {
        public string? Password { get; set; }
    }

    [HttpPost]
    public async Task<IActionResult> Create([FromBody] CreateGuildRequest request, CancellationToken ct)
    {
        var userId = UserId();
        if (userId == null)
        {
            return Unauthorized();
        }

        var name = (request.Name ?? string.Empty).Trim();
        if (name.Length < 2 || name.Length > 80)
        {
            return BadRequest(new { error = "name must be 2-80 characters" });
        }

        if (await _db.GuildMemberships.CountAsync(m => m.UserId == userId, ct) >= MaxGuildsPerUser)
        {
            return BadRequest(new { error = $"you can only be in up to {MaxGuildsPerUser} guilds" });
        }

        var guild = new Guild
        {
            Name = name,
            Code = await GenerateUniqueCodeAsync(ct),
            OwnerUserId = userId,
        };
        if (!string.IsNullOrWhiteSpace(request.Password))
        {
            guild.PasswordHash = _hasher.HashPassword(guild, request.Password);
        }

        _db.Guilds.Add(guild);
        _db.GuildMemberships.Add(new GuildMembership
        {
            GuildId = guild.Id,
            UserId = userId,
            DisplayName = await ResolveDisplayNameAsync(userId, ct),
        });
        await _db.SaveChangesAsync(ct);

        return Ok(new { id = guild.Id, name = guild.Name, code = guild.Code, isOwner = true, memberCount = 1 });
    }

    [HttpPost("join")]
    public async Task<IActionResult> Join([FromBody] JoinGuildRequest request, CancellationToken ct)
    {
        var userId = UserId();
        if (userId == null)
        {
            return Unauthorized();
        }

        var code = (request.Code ?? string.Empty).Trim().ToUpperInvariant();
        var guild = await _db.Guilds.FirstOrDefaultAsync(g => g.Code == code, ct);
        if (guild == null)
        {
            return NotFound(new { error = "no guild with that code" });
        }

        if (guild.PasswordHash != null)
        {
            var result = _hasher.VerifyHashedPassword(guild, guild.PasswordHash, request.Password ?? string.Empty);
            if (result == PasswordVerificationResult.Failed)
            {
                return Unauthorized(new { error = "incorrect password" });
            }
        }

        var existing = await _db.GuildMemberships
            .FirstOrDefaultAsync(m => m.GuildId == guild.Id && m.UserId == userId, ct);
        if (existing != null)
        {
            return Ok(new { id = guild.Id, name = guild.Name, code = guild.Code, alreadyMember = true });
        }

        if (await _db.GuildMemberships.CountAsync(m => m.UserId == userId, ct) >= MaxGuildsPerUser)
        {
            return BadRequest(new { error = $"you can only be in up to {MaxGuildsPerUser} guilds" });
        }

        _db.GuildMemberships.Add(new GuildMembership
        {
            GuildId = guild.Id,
            UserId = userId,
            DisplayName = await ResolveDisplayNameAsync(userId, ct),
        });
        await _db.SaveChangesAsync(ct);

        var memberCount = await _db.GuildMemberships.CountAsync(m => m.GuildId == guild.Id, ct);
        return Ok(new { id = guild.Id, name = guild.Name, code = guild.Code, isOwner = false, memberCount });
    }

    [HttpGet("mine")]
    public async Task<IActionResult> Mine(CancellationToken ct)
    {
        var userId = UserId();
        if (userId == null)
        {
            return Unauthorized();
        }

        var memberships = await _db.GuildMemberships.Where(m => m.UserId == userId).ToListAsync(ct);
        var guildIds = memberships.Select(m => m.GuildId).ToList();
        var guilds = await _db.Guilds.Where(g => guildIds.Contains(g.Id)).ToListAsync(ct);
        var counts = await _db.GuildMemberships
            .Where(m => guildIds.Contains(m.GuildId))
            .GroupBy(m => m.GuildId)
            .Select(g => new { GuildId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(g => g.GuildId, g => g.Count, ct);

        var result = guilds.Select(g => new
        {
            id = g.Id,
            name = g.Name,
            code = g.Code,
            isOwner = g.OwnerUserId == userId,
            memberCount = counts.GetValueOrDefault(g.Id, 1),
        });

        return Ok(result);
    }

    [HttpGet("{guildId}")]
    public async Task<IActionResult> GetGuild(Guid guildId, CancellationToken ct)
    {
        var userId = UserId();
        if (userId == null)
        {
            return Unauthorized();
        }

        var guild = await _db.Guilds.FindAsync([guildId], ct);
        if (guild == null)
        {
            return NotFound();
        }

        var myMembership = await _db.GuildMemberships
            .FirstOrDefaultAsync(m => m.GuildId == guildId && m.UserId == userId, ct);
        if (myMembership == null)
        {
            return Forbid();
        }

        var (ranking, feed, memberCount) = await BuildViewAsync(guild, userId, ct);

        return Ok(new
        {
            id = guild.Id,
            name = guild.Name,
            code = guild.Code,
            isOwner = guild.OwnerUserId == userId,
            hasPassword = guild.PasswordHash != null,
            memberCount,
            mySharing = new
            {
                shareAllProjects = myMembership.ShareAllProjects,
                sharedProjectNames = myMembership.SharedProjectNames,
                shareFocusSessions = myMembership.ShareFocusSessions,
                shareWorkoutSessions = myMembership.ShareWorkoutSessions,
            },
            ranking,
            feed,
        });
    }

    [HttpPut("{guildId}/sharing")]
    public async Task<IActionResult> UpdateSharing(
        Guid guildId,
        [FromBody] UpdateSharingRequest request,
        CancellationToken ct)
    {
        var userId = UserId();
        if (userId == null)
        {
            return Unauthorized();
        }

        var membership = await _db.GuildMemberships
            .FirstOrDefaultAsync(m => m.GuildId == guildId && m.UserId == userId, ct);
        if (membership == null)
        {
            return NotFound();
        }

        membership.ShareAllProjects = request.ShareAllProjects;
        membership.SharedProjectNames = request.SharedProjectNames?
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .Select(n => n.Trim())
            .Distinct(StringComparer.Ordinal)
            .ToList() ?? [];
        membership.ShareFocusSessions = request.ShareFocusSessions;
        membership.ShareWorkoutSessions = request.ShareWorkoutSessions;
        membership.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);

        return Ok(new { success = true });
    }

    [HttpPost("{guildId}/posts")]
    public async Task<IActionResult> CreatePost(Guid guildId, [FromBody] CreatePostRequest request, CancellationToken ct)
    {
        var userId = UserId();
        if (userId == null)
        {
            return Unauthorized();
        }

        var membership = await _db.GuildMemberships
            .FirstOrDefaultAsync(m => m.GuildId == guildId && m.UserId == userId, ct);
        if (membership == null)
        {
            return Forbid();
        }

        var text = (request.Text ?? string.Empty).Trim();
        if (text.Length == 0 || text.Length > 2000)
        {
            return BadRequest(new { error = "text must be 1-2000 characters" });
        }

        _db.GuildPosts.Add(new GuildPost
        {
            GuildId = guildId,
            UserId = userId,
            DisplayName = membership.DisplayName,
            Text = text,
        });
        await _db.SaveChangesAsync(ct);

        return Ok(new { success = true });
    }

    [HttpPut("{guildId}/password")]
    public async Task<IActionResult> SetPassword(Guid guildId, [FromBody] SetPasswordRequest request, CancellationToken ct)
    {
        var userId = UserId();
        if (userId == null)
        {
            return Unauthorized();
        }

        var guild = await _db.Guilds.FindAsync([guildId], ct);
        if (guild == null)
        {
            return NotFound();
        }

        if (guild.OwnerUserId != userId)
        {
            return Forbid();
        }

        guild.PasswordHash = string.IsNullOrWhiteSpace(request.Password)
            ? null
            : _hasher.HashPassword(guild, request.Password);
        await _db.SaveChangesAsync(ct);

        return Ok(new { hasPassword = guild.PasswordHash != null });
    }

    [HttpDelete("{guildId}/leave")]
    public async Task<IActionResult> Leave(Guid guildId, CancellationToken ct)
    {
        var userId = UserId();
        if (userId == null)
        {
            return Unauthorized();
        }

        var membership = await _db.GuildMemberships
            .FirstOrDefaultAsync(m => m.GuildId == guildId && m.UserId == userId, ct);
        if (membership == null)
        {
            return NotFound();
        }

        _db.GuildMemberships.Remove(membership);

        var guild = await _db.Guilds.FindAsync([guildId], ct);
        if (guild != null && guild.OwnerUserId == userId)
        {
            var nextOwner = await _db.GuildMemberships
                .Where(m => m.GuildId == guildId && m.UserId != userId)
                .OrderBy(m => m.JoinedAt)
                .FirstOrDefaultAsync(ct);
            if (nextOwner != null)
            {
                guild.OwnerUserId = nextOwner.UserId;
            }
            else
            {
                _db.Guilds.Remove(guild);
            }
        }

        await _db.SaveChangesAsync(ct);
        return Ok(new { success = true });
    }

    private async Task<(List<GuildRankingEntry> Ranking, List<GuildFeedEntry> Feed, int MemberCount)> BuildViewAsync(
        Guild guild,
        string? currentUserId,
        CancellationToken ct)
    {
        var (memberships, payloads, posts) = await GuildQueries.LoadAsync(_db, guild.Id, ct);
        var (ranking, feed) = GuildViewBuilder.Build(memberships, payloads, posts, currentUserId);
        return (ranking, feed, memberships.Count);
    }

    private async Task<string> GenerateUniqueCodeAsync(CancellationToken ct)
    {
        for (var attempt = 0; attempt < 20; attempt++)
        {
            var code = RandomCode();
            if (!await _db.Guilds.AnyAsync(g => g.Code == code, ct))
            {
                return code;
            }
        }

        throw new InvalidOperationException("could not generate a unique guild code");
    }

    private static string RandomCode()
    {
        Span<char> chars = stackalloc char[6];
        for (var i = 0; i < chars.Length; i++)
        {
            chars[i] = CodeAlphabet[RandomNumberGenerator.GetInt32(CodeAlphabet.Length)];
        }

        return new string(chars);
    }

    private async Task<string> ResolveDisplayNameAsync(string userId, CancellationToken ct)
    {
        var profile = await _db.PublicProfiles.FindAsync([userId], ct);
        if (!string.IsNullOrWhiteSpace(profile?.DisplayName))
        {
            return profile!.DisplayName;
        }

        var user = await _users.FindByIdAsync(userId);
        var email = user?.Email;
        if (!string.IsNullOrWhiteSpace(email))
        {
            var at = email.IndexOf('@');
            return at > 0 ? email[..at] : email;
        }

        return "Member";
    }

    private string? UserId()
    {
        return User.FindFirstValue(ClaimTypes.NameIdentifier)
            ?? User.FindFirstValue("sub");
    }
}
