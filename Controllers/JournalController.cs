using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TodoApi.Data;
using TodoApi.Models;

namespace TodoApi.Controllers;

/// Receives journal entries the app published to friends. Writes are
/// idempotent on (user, clientId) so the app's offline outbox can retry
/// blindly; friends read them through `FriendController`.
[ApiController]
[Authorize]
[Route("api/journal")]
public class JournalController : ControllerBase
{
    public const int MaxMediaBytes = 15 * 1024 * 1024;
    private static readonly HashSet<string> Types = ["text", "image", "audio"];

    private readonly TodoContext _db;

    public JournalController(TodoContext db)
    {
        _db = db;
    }

    public class PublishRequest
    {
        public string? ClientId { get; set; }
        public string? Type { get; set; }
        public string? Text { get; set; }
        public DateTime? CreatedAt { get; set; }
        public int? DurationMs { get; set; }
        public string? MediaBase64 { get; set; }
        public string? MediaContentType { get; set; }
    }

    [HttpPost("posts")]
    [RequestSizeLimit(32 * 1024 * 1024)]
    public async Task<IActionResult> Publish([FromBody] PublishRequest request, CancellationToken ct)
    {
        var userId = UserId();
        if (userId == null)
        {
            return Unauthorized();
        }

        var clientId = (request.ClientId ?? string.Empty).Trim();
        var type = (request.Type ?? string.Empty).Trim().ToLowerInvariant();
        if (clientId.Length == 0 || clientId.Length > 64)
        {
            return BadRequest(new { error = "clientId is required" });
        }

        if (!Types.Contains(type))
        {
            return BadRequest(new { error = "type must be text, image or audio" });
        }

        var text = request.Text?.Trim();
        if (text is { Length: > 10000 })
        {
            return BadRequest(new { error = "text is too long" });
        }

        byte[]? media = null;
        if (type != "text")
        {
            if (string.IsNullOrEmpty(request.MediaBase64))
            {
                return BadRequest(new { error = "media is required" });
            }

            try
            {
                media = Convert.FromBase64String(request.MediaBase64);
            }
            catch (FormatException)
            {
                return BadRequest(new { error = "media is not valid base64" });
            }

            if (media.Length > MaxMediaBytes)
            {
                return BadRequest(new { error = "media is too large" });
            }
        }
        else if (string.IsNullOrEmpty(text))
        {
            return BadRequest(new { error = "text is required" });
        }

        var post = await _db.JournalPosts
            .FirstOrDefaultAsync(p => p.UserId == userId && p.ClientId == clientId, ct);
        if (post == null)
        {
            post = new JournalPost { UserId = userId, ClientId = clientId };
            _db.JournalPosts.Add(post);
        }

        post.Type = type;
        post.Text = string.IsNullOrEmpty(text) ? null : text;
        post.DurationMs = request.DurationMs;
        post.CreatedAt = (request.CreatedAt ?? DateTime.UtcNow).ToUniversalTime();
        post.UploadedAt = DateTime.UtcNow;
        post.MediaContentType = media == null ? null : (request.MediaContentType ?? "application/octet-stream");

        var existingMedia = await _db.JournalPostMedia.FindAsync([post.Id], ct);
        if (media == null)
        {
            if (existingMedia != null)
            {
                _db.JournalPostMedia.Remove(existingMedia);
            }
        }
        else if (existingMedia == null)
        {
            _db.JournalPostMedia.Add(new JournalPostMedia { PostId = post.Id, Bytes = media });
        }
        else
        {
            existingMedia.Bytes = media;
        }

        await _db.SaveChangesAsync(ct);
        return Ok(new { id = post.Id, clientId });
    }

    [HttpDelete("posts/{clientId}")]
    public async Task<IActionResult> Unpublish(string clientId, CancellationToken ct)
    {
        var userId = UserId();
        if (userId == null)
        {
            return Unauthorized();
        }

        var post = await _db.JournalPosts
            .FirstOrDefaultAsync(p => p.UserId == userId && p.ClientId == clientId, ct);
        if (post != null)
        {
            _db.JournalPosts.Remove(post);
            await _db.SaveChangesAsync(ct);
        }

        // Idempotent: already gone is success, so the outbox can drop it.
        return Ok(new { success = true });
    }

    private string? UserId()
    {
        return User.FindFirstValue(ClaimTypes.NameIdentifier)
            ?? User.FindFirstValue("sub");
    }
}
