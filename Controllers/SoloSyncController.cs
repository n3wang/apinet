using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using TodoApi.Data;
using TodoApi.Models;
using TodoApi.Solo;

namespace TodoApi.Controllers;

/// Snapshot sync for the Solo app (see the app's docs/designs/d005-multi-device-sync.md).
///
/// Request body: either the snapshot itself (legacy) or an envelope
///   { "payload": {…full or partial snapshot…}, "baseVersion": "123" }
/// where baseVersion is the stored version the device last applied.
///
/// Response: { exists, schemaVersion, version, payloadKind, payload }
///   payloadKind "full"  → payload is the whole merged snapshot
///   payloadKind "delta" → the device's base was current; payload holds only
///                         what the server resolved differently from what the
///                         device sent (often empty)
[ApiController]
[Authorize]
[Route("api/solo")]
public class SoloSyncController : ControllerBase
{
    private const int MaxWriteAttempts = 4;

    private readonly TodoContext _db;

    public SoloSyncController(TodoContext db)
    {
        _db = db;
    }

    [HttpGet("snapshot")]
    public async Task<IActionResult> GetSnapshot(CancellationToken ct)
    {
        var userId = UserId();
        if (userId == null)
        {
            return Unauthorized();
        }

        var row = await _db.SoloSnapshots.AsNoTracking().FirstOrDefaultAsync(r => r.UserId == userId, ct);
        if (row == null || !row.HasData)
        {
            return Ok(new { exists = false, schemaVersion = 1, version = (string?)null, payload = (object?)null });
        }

        var etag = ETag(row.Version);
        Response.Headers.ETag = etag;
        if (Request.Headers.IfNoneMatch.Contains(etag))
        {
            return StatusCode(StatusCodes.Status304NotModified);
        }

        return Ok(new
        {
            exists = true,
            schemaVersion = row.SchemaVersion,
            version = row.Version.ToString(),
            payloadKind = "full",
            payload = JsonNode.Parse(row.Payload.RootElement.GetRawText()),
        });
    }

    [HttpPut("snapshot")]
    public Task<IActionResult> PutSnapshot([FromBody] JsonElement body, CancellationToken ct) =>
        MergeAndRespond(body, ct);

    [HttpPost("merge")]
    public Task<IActionResult> Merge([FromBody] JsonElement body, CancellationToken ct) =>
        MergeAndRespond(body, ct);

    private async Task<IActionResult> MergeAndRespond(JsonElement body, CancellationToken ct)
    {
        var userId = UserId();
        if (userId == null)
        {
            return Unauthorized();
        }

        var (incoming, baseVersion) = Normalize(body);

        // Optimistic concurrency: two devices merging at once both read the
        // same version; the second SaveChanges fails and re-merges on top of
        // the first instead of overwriting it.
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return await MergeOnce(userId, incoming, baseVersion, ct);
            }
            catch (Exception ex) when (attempt < MaxWriteAttempts && IsWriteConflict(ex))
            {
                _db.ChangeTracker.Clear();
            }
        }
    }

    private async Task<IActionResult> MergeOnce(
        string userId, JsonObject incoming, string? baseVersion, CancellationToken ct)
    {
        var row = await _db.SoloSnapshots.FirstOrDefaultAsync(r => r.UserId == userId, ct);
        JsonNode? existing = row is { HasData: true }
            ? JsonNode.Parse(row.Payload.RootElement.GetRawText())
            : null;
        var baseIsCurrent = row is { HasData: true }
            && baseVersion != null
            && baseVersion == row.Version.ToString();

        var merged = SoloSnapshotMerger.Merge(existing, incoming);
        var schemaVersion = ReadSchemaVersion(merged);

        if (existing == null || !SoloSnapshotMerger.SameContent(existing, merged))
        {
            if (row == null)
            {
                row = new SoloSnapshot { UserId = userId };
                _db.SoloSnapshots.Add(row);
            }

            row.Payload = JsonDocument.Parse(merged.ToJsonString());
            row.SchemaVersion = schemaVersion;
            row.UpdatedAt = DateTime.UtcNow;
            row.HasData = true;
            await _db.SaveChangesAsync(ct);
        }
        else
        {
            // Nothing changed: keep the stored payload (and its version) as is.
            merged = existing.AsObject();
        }

        Response.Headers.ETag = ETag(row!.Version);
        var payload = baseIsCurrent ? SoloSnapshotMerger.Corrections(merged, incoming) : merged;
        return Ok(new
        {
            exists = true,
            schemaVersion,
            version = row.Version.ToString(),
            payloadKind = baseIsCurrent ? "delta" : "full",
            payload,
        });
    }

    private static bool IsWriteConflict(Exception ex) =>
        ex is DbUpdateConcurrencyException
        || ex is DbUpdateException { InnerException: PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } };

    private static string ETag(uint version) => $"\"{version}\"";

    private string? UserId()
    {
        return User.FindFirstValue(ClaimTypes.NameIdentifier)
            ?? User.FindFirstValue("sub");
    }

    private static (JsonObject Payload, string? BaseVersion) Normalize(JsonElement body)
    {
        if (body.ValueKind != JsonValueKind.Object)
        {
            return (new JsonObject(), null);
        }

        if (body.TryGetProperty("payload", out var nested) && nested.ValueKind == JsonValueKind.Object)
        {
            string? baseVersion = null;
            if (body.TryGetProperty("baseVersion", out var v))
            {
                baseVersion = v.ValueKind switch
                {
                    JsonValueKind.String => v.GetString(),
                    JsonValueKind.Number => v.GetRawText(),
                    _ => null,
                };
            }

            return (JsonNode.Parse(nested.GetRawText()) as JsonObject ?? new JsonObject(), baseVersion);
        }

        return (JsonNode.Parse(body.GetRawText()) as JsonObject ?? new JsonObject(), null);
    }

    private static int ReadSchemaVersion(JsonObject payload)
    {
        if (payload["schemaVersion"] is JsonValue v && v.TryGetValue<int>(out var n))
        {
            return n;
        }

        return 1;
    }
}
