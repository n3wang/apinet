using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TodoApi.Data;
using TodoApi.Models;
using TodoApi.Solo;

namespace TodoApi.Controllers;

/// 1:1 friends graph. Adding a friend is instant and mutual (like a guild
/// join): redeeming someone's invite code creates both [Friendship] rows.
/// Each row carries its owner's outbound sharing prefs, so what you see of a
/// friend is filtered by *their* row toward you — derived at read time from
/// their synced `SoloSnapshot`, same as guilds.
[ApiController]
[Authorize]
[Route("api/friends")]
public class FriendController : ControllerBase
{
    private const int MaxFriendsPerUser = 200;
    private const int CodeLength = 8;
    private const int RecentLimit = 30;
    private const string CodeAlphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789"; // no O/0, I/1

    private readonly TodoContext _db;
    private readonly UserManager<IdentityUser> _users;

    public FriendController(TodoContext db, UserManager<IdentityUser> users)
    {
        _db = db;
        _users = users;
    }

    public class JoinRequest
    {
        public string? Code { get; set; }
    }

    /// Partial update of what I share with a friend: only the fields sent
    /// change, so a client that doesn't know a newer field never resets it.
    public class UpdateSharingRequest
    {
        public bool? ShareFocusSessions { get; set; }
        public bool? ShareWorkoutSessions { get; set; }
        public bool? ShareJournal { get; set; }
        public bool? ShareProjectNames { get; set; }

        /// Applies the fields that were sent. Returns true if anything changed.
        public bool ApplyTo(Friendship friendship)
        {
            var changed = false;
            void Set(bool? value, Func<bool> get, Action<bool> set)
            {
                if (value is bool v && v != get())
                {
                    set(v);
                    changed = true;
                }
            }

            Set(ShareFocusSessions, () => friendship.ShareFocusSessions, v => friendship.ShareFocusSessions = v);
            Set(ShareWorkoutSessions, () => friendship.ShareWorkoutSessions, v => friendship.ShareWorkoutSessions = v);
            Set(ShareJournal, () => friendship.ShareJournal, v => friendship.ShareJournal = v);
            Set(ShareProjectNames, () => friendship.ShareProjectNames, v => friendship.ShareProjectNames = v);
            if (changed)
            {
                friendship.UpdatedAt = DateTime.UtcNow;
            }

            return changed;
        }
    }

    /// Same fields for several friends at once (all friends when
    /// [FriendUserIds] is null): the "all" toggles in the sharing table.
    public class BulkUpdateSharingRequest : UpdateSharingRequest
    {
        public List<string>? FriendUserIds { get; set; }
    }

    private static object SharingView(Friendship? f) => new
    {
        shareFocusSessions = f?.ShareFocusSessions ?? false,
        shareWorkoutSessions = f?.ShareWorkoutSessions ?? false,
        shareJournal = f?.ShareJournal ?? false,
        shareProjectNames = f?.ShareProjectNames ?? false,
    };

    [HttpGet("invite")]
    public async Task<IActionResult> Invite(CancellationToken ct)
    {
        var userId = UserId();
        if (userId == null)
        {
            return Unauthorized();
        }

        var code = await _db.FriendCodes.FindAsync([userId], ct);
        if (code == null)
        {
            code = new FriendCode { UserId = userId, Code = await GenerateUniqueCodeAsync(ct) };
            _db.FriendCodes.Add(code);
            await _db.SaveChangesAsync(ct);
        }

        return Ok(InviteView(code));
    }

    /// Issues a fresh code; the old link stops working. Existing friends stay.
    [HttpPost("invite/reset")]
    public async Task<IActionResult> ResetInvite(CancellationToken ct)
    {
        var userId = UserId();
        if (userId == null)
        {
            return Unauthorized();
        }

        var existing = await _db.FriendCodes.FindAsync([userId], ct);
        if (existing != null)
        {
            _db.FriendCodes.Remove(existing);
            await _db.SaveChangesAsync(ct);
        }

        var code = new FriendCode { UserId = userId, Code = await GenerateUniqueCodeAsync(ct) };
        _db.FriendCodes.Add(code);
        await _db.SaveChangesAsync(ct);
        return Ok(InviteView(code));
    }

    [HttpPost("join")]
    public async Task<IActionResult> Join([FromBody] JoinRequest request, CancellationToken ct)
    {
        var userId = UserId();
        if (userId == null)
        {
            return Unauthorized();
        }

        var code = NormalizeCode(request.Code);
        if (code.Length == 0)
        {
            return BadRequest(new { error = "enter a friend code or link" });
        }

        var invite = await _db.FriendCodes.FirstOrDefaultAsync(c => c.Code == code, ct);
        if (invite == null)
        {
            return NotFound(new { error = "no one has that friend code" });
        }

        var friendUserId = invite.UserId;
        if (friendUserId == userId)
        {
            return BadRequest(new { error = "that's your own friend code" });
        }

        var displayName = await DisplayNames.ResolveAsync(_db, _users, friendUserId, ct);

        var existing = await _db.Friendships
            .Where(f => (f.UserId == userId && f.FriendUserId == friendUserId)
                || (f.UserId == friendUserId && f.FriendUserId == userId))
            .ToListAsync(ct);
        var mine = existing.FirstOrDefault(f => f.UserId == userId);
        var theirs = existing.FirstOrDefault(f => f.UserId == friendUserId);
        if (mine != null && theirs != null)
        {
            return Ok(new { userId = friendUserId, displayName, alreadyFriends = true });
        }

        if (mine == null && await _db.Friendships.CountAsync(f => f.UserId == userId, ct) >= MaxFriendsPerUser)
        {
            return BadRequest(new { error = $"you can have up to {MaxFriendsPerUser} friends" });
        }

        if (theirs == null && await _db.Friendships.CountAsync(f => f.UserId == friendUserId, ct) >= MaxFriendsPerUser)
        {
            return BadRequest(new { error = "their friend list is full" });
        }

        if (mine == null)
        {
            _db.Friendships.Add(new Friendship { UserId = userId, FriendUserId = friendUserId });
        }

        if (theirs == null)
        {
            _db.Friendships.Add(new Friendship { UserId = friendUserId, FriendUserId = userId });
        }

        await _db.SaveChangesAsync(ct);
        return Ok(new { userId = friendUserId, displayName, alreadyFriends = false });
    }

    [HttpGet("mine")]
    public async Task<IActionResult> Mine(CancellationToken ct)
    {
        var userId = UserId();
        if (userId == null)
        {
            return Unauthorized();
        }

        var mine = await _db.Friendships.Where(f => f.UserId == userId).ToListAsync(ct);
        var friendIds = mine.Select(f => f.FriendUserId).ToList();

        // Their rows toward me decide what I may see of them.
        var theirs = await _db.Friendships
            .Where(f => f.FriendUserId == userId && friendIds.Contains(f.UserId))
            .ToDictionaryAsync(f => f.UserId, ct);
        var payloads = await LoadPayloadsAsync(friendIds, ct);
        var profiles = await _db.PublicProfiles
            .Where(p => friendIds.Contains(p.UserId))
            .ToDictionaryAsync(p => p.UserId, ct);

        var result = new List<object>();
        foreach (var friendship in mine)
        {
            var friendId = friendship.FriendUserId;
            payloads.TryGetValue(friendId, out var payload);
            var progress = theirs.TryGetValue(friendId, out var theirRow)
                ? GuildProgressReader.Read(payload, ShareFilter.From(theirRow))
                : new GuildMemberProgress(0, 0, []);
            var last = progress.Entries.FirstOrDefault();
            profiles.TryGetValue(friendId, out var profile);
            var displayName = !string.IsNullOrWhiteSpace(profile?.DisplayName)
                ? profile!.DisplayName
                : await DisplayNames.ResolveAsync(_db, _users, friendId, ct);

            result.Add(new
            {
                userId = friendId,
                displayName,
                handle = profile?.Handle,
                since = friendship.CreatedAt,
                mySharing = SharingView(friendship),
                theirSharing = SharingView(theirRow),
                totalMinutes = progress.TotalMinutes,
                totalSessions = progress.TotalSessions,
                lastActivity = last == null
                    ? null
                    : new { type = last.Type, date = last.Date, minutes = last.Minutes, projectName = last.ProjectName },
            });
        }

        return Ok(result);
    }

    [HttpGet("{friendUserId}")]
    public async Task<IActionResult> Get(string friendUserId, CancellationToken ct)
    {
        var userId = UserId();
        if (userId == null)
        {
            return Unauthorized();
        }

        var (mine, theirs) = await LoadPairAsync(userId, friendUserId, ct);
        if (mine == null)
        {
            return NotFound();
        }

        var payloads = await LoadPayloadsAsync([friendUserId], ct);
        payloads.TryGetValue(friendUserId, out var payload);
        var progress = theirs == null
            ? new GuildMemberProgress(0, 0, [])
            : GuildProgressReader.Read(payload, ShareFilter.From(theirs));
        var profile = await _db.PublicProfiles.FindAsync([friendUserId], ct);

        return Ok(new
        {
            userId = friendUserId,
            displayName = await DisplayNames.ResolveAsync(_db, _users, friendUserId, ct),
            handle = profile?.Handle,
            since = mine.CreatedAt,
            mySharing = SharingView(mine),
            theirSharing = SharingView(theirs),
            totalMinutes = progress.TotalMinutes,
            totalSessions = progress.TotalSessions,
            focusSessions = progress.Entries.Count(e => e.Type == "focus"),
            workoutSessions = progress.Entries.Count(e => e.Type == "workout"),
            recent = progress.Entries.Take(RecentLimit).Select(e => new
            {
                type = e.Type,
                date = e.Date,
                minutes = e.Minutes,
                projectName = e.ProjectName,
            }),
        });
    }

    [HttpPut("{friendUserId}/sharing")]
    public async Task<IActionResult> UpdateSharing(
        string friendUserId,
        [FromBody] UpdateSharingRequest request,
        CancellationToken ct)
    {
        var userId = UserId();
        if (userId == null)
        {
            return Unauthorized();
        }

        var mine = await _db.Friendships
            .FirstOrDefaultAsync(f => f.UserId == userId && f.FriendUserId == friendUserId, ct);
        if (mine == null)
        {
            return NotFound();
        }

        if (request.ApplyTo(mine))
        {
            await _db.SaveChangesAsync(ct);
        }

        return Ok(new { success = true, mySharing = SharingView(mine) });
    }

    [HttpPut("sharing")]
    public async Task<IActionResult> UpdateSharingBulk(
        [FromBody] BulkUpdateSharingRequest request,
        CancellationToken ct)
    {
        var userId = UserId();
        if (userId == null)
        {
            return Unauthorized();
        }

        var query = _db.Friendships.Where(f => f.UserId == userId);
        if (request.FriendUserIds != null)
        {
            query = query.Where(f => request.FriendUserIds.Contains(f.FriendUserId));
        }

        var rows = await query.ToListAsync(ct);
        var changed = rows.Count(request.ApplyTo);
        if (changed > 0)
        {
            await _db.SaveChangesAsync(ct);
        }

        return Ok(new { success = true, updated = changed, friends = rows.Count });
    }

    /// The friend's journal entries published to friends, newest first,
    /// gated by their `ShareJournal` toward me. Page with `before`.
    [HttpGet("{friendUserId}/journal")]
    public async Task<IActionResult> Journal(
        string friendUserId,
        [FromQuery] DateTime? before,
        [FromQuery] int limit = 30,
        CancellationToken ct = default)
    {
        var userId = UserId();
        if (userId == null)
        {
            return Unauthorized();
        }

        var (mine, theirs) = await LoadPairAsync(userId, friendUserId, ct);
        if (mine == null)
        {
            return NotFound();
        }

        if (theirs == null || !theirs.ShareJournal)
        {
            return Ok(Array.Empty<object>());
        }

        var query = _db.JournalPosts.Where(p => p.UserId == friendUserId);
        if (before != null)
        {
            var cutoff = before.Value.ToUniversalTime();
            query = query.Where(p => p.CreatedAt < cutoff);
        }

        var posts = await query
            .OrderByDescending(p => p.CreatedAt)
            .Take(Math.Clamp(limit, 1, 100))
            .Select(p => new
            {
                id = p.Id,
                type = p.Type,
                text = p.Text,
                createdAt = p.CreatedAt,
                durationMs = p.DurationMs,
                mediaContentType = p.MediaContentType,
            })
            .ToListAsync(ct);
        return Ok(posts);
    }

    [HttpGet("{friendUserId}/journal/{postId:guid}/media")]
    public async Task<IActionResult> JournalMedia(string friendUserId, Guid postId, CancellationToken ct)
    {
        var userId = UserId();
        if (userId == null)
        {
            return Unauthorized();
        }

        var (mine, theirs) = await LoadPairAsync(userId, friendUserId, ct);
        if (mine == null || theirs == null || !theirs.ShareJournal)
        {
            return NotFound();
        }

        var post = await _db.JournalPosts
            .FirstOrDefaultAsync(p => p.Id == postId && p.UserId == friendUserId, ct);
        var media = post == null ? null : await _db.JournalPostMedia.FindAsync([postId], ct);
        if (media == null)
        {
            return NotFound();
        }

        return File(media.Bytes, post!.MediaContentType ?? "application/octet-stream");
    }

    /// Unfriending removes both directions.
    [HttpDelete("{friendUserId}")]
    public async Task<IActionResult> Remove(string friendUserId, CancellationToken ct)
    {
        var userId = UserId();
        if (userId == null)
        {
            return Unauthorized();
        }

        var rows = await _db.Friendships
            .Where(f => (f.UserId == userId && f.FriendUserId == friendUserId)
                || (f.UserId == friendUserId && f.FriendUserId == userId))
            .ToListAsync(ct);
        if (rows.Count == 0)
        {
            return NotFound();
        }

        _db.Friendships.RemoveRange(rows);
        await _db.SaveChangesAsync(ct);
        return Ok(new { success = true });
    }

    /// Accepts a bare code or a full invite link (`.../f/CODE`, `?code=CODE`).
    public static string NormalizeCode(string? raw)
    {
        var value = (raw ?? string.Empty).Trim();
        if (value.Length == 0)
        {
            return string.Empty;
        }

        if (Uri.TryCreate(value, UriKind.Absolute, out var uri) && uri.Scheme.StartsWith("http"))
        {
            var query = System.Web.HttpUtility.ParseQueryString(uri.Query)["code"];
            value = !string.IsNullOrWhiteSpace(query)
                ? query
                : uri.AbsolutePath.TrimEnd('/').Split('/').LastOrDefault() ?? string.Empty;
        }

        return new string(value.Where(char.IsLetterOrDigit).ToArray()).ToUpperInvariant();
    }

    private static object InviteView(FriendCode code) => new
    {
        code = code.Code,
        path = $"/f/{code.Code}",
    };

    private async Task<(Friendship? Mine, Friendship? Theirs)> LoadPairAsync(
        string userId,
        string friendUserId,
        CancellationToken ct)
    {
        var rows = await _db.Friendships
            .Where(f => (f.UserId == userId && f.FriendUserId == friendUserId)
                || (f.UserId == friendUserId && f.FriendUserId == userId))
            .ToListAsync(ct);
        return (rows.FirstOrDefault(f => f.UserId == userId), rows.FirstOrDefault(f => f.UserId == friendUserId));
    }

    private async Task<Dictionary<string, JsonObject?>> LoadPayloadsAsync(List<string> userIds, CancellationToken ct)
    {
        var snapshots = await _db.SoloSnapshots
            .Where(s => userIds.Contains(s.UserId) && s.HasData)
            .ToListAsync(ct);
        return snapshots.ToDictionary(
            s => s.UserId,
            s => JsonNode.Parse(s.Payload.RootElement.GetRawText()) as JsonObject);
    }

    private async Task<string> GenerateUniqueCodeAsync(CancellationToken ct)
    {
        for (var attempt = 0; attempt < 20; attempt++)
        {
            Span<char> chars = stackalloc char[CodeLength];
            for (var i = 0; i < chars.Length; i++)
            {
                chars[i] = CodeAlphabet[RandomNumberGenerator.GetInt32(CodeAlphabet.Length)];
            }

            var code = new string(chars);
            if (!await _db.FriendCodes.AnyAsync(c => c.Code == code, ct))
            {
                return code;
            }
        }

        throw new InvalidOperationException("could not generate a unique friend code");
    }

    private string? UserId()
    {
        return User.FindFirstValue(ClaimTypes.NameIdentifier)
            ?? User.FindFirstValue("sub");
    }
}
