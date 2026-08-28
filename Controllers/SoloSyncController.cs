using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TodoApi.Data;
using TodoApi.Models;
using TodoApi.Solo;

namespace TodoApi.Controllers;

[ApiController]
[Authorize]
[Route("api/solo")]
public class SoloSyncController : ControllerBase
{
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

        var row = await _db.SoloSnapshots.FindAsync([userId], ct);
        if (row == null || !row.HasData)
        {
            return Ok(new { exists = false, schemaVersion = 1, payload = (object?)null });
        }

        return Ok(new
        {
            exists = true,
            schemaVersion = row.SchemaVersion,
            payload = JsonNode.Parse(row.Payload.RootElement.GetRawText()),
        });
    }

    [HttpPut("snapshot")]
    public async Task<IActionResult> PutSnapshot([FromBody] JsonElement body, CancellationToken ct)
    {
        var userId = UserId();
        if (userId == null)
        {
            return Unauthorized();
        }

        var incoming = Normalize(body);
        var row = await _db.SoloSnapshots.FindAsync([userId], ct);
        JsonObject payload;
        if (row is { HasData: true })
        {
            var existing = JsonNode.Parse(row.Payload.RootElement.GetRawText());
            payload = SoloSnapshotMerger.Merge(existing, incoming);
        }
        else
        {
            payload = incoming;
        }

        var version = ReadSchemaVersion(payload);
        if (row == null)
        {
            row = new SoloSnapshot { UserId = userId };
            _db.SoloSnapshots.Add(row);
        }

        row.Payload = JsonDocument.Parse(payload.ToJsonString());
        row.SchemaVersion = version;
        row.UpdatedAt = DateTime.UtcNow;
        row.HasData = true;
        await _db.SaveChangesAsync(ct);

        return Ok(new { exists = true, schemaVersion = version, payload });
    }

    [HttpPost("merge")]
    public async Task<IActionResult> Merge([FromBody] JsonElement body, CancellationToken ct)
    {
        var userId = UserId();
        if (userId == null)
        {
            return Unauthorized();
        }

        var incoming = Normalize(body);
        var row = await _db.SoloSnapshots.FindAsync([userId], ct);
        JsonNode? existing = null;
        if (row is { HasData: true })
        {
            existing = JsonNode.Parse(row.Payload.RootElement.GetRawText());
        }

        var merged = SoloSnapshotMerger.Merge(existing, incoming);
        var version = ReadSchemaVersion(merged);

        if (row == null)
        {
            row = new SoloSnapshot { UserId = userId };
            _db.SoloSnapshots.Add(row);
        }

        row.Payload = JsonDocument.Parse(merged.ToJsonString());
        row.SchemaVersion = version;
        row.UpdatedAt = DateTime.UtcNow;
        row.HasData = true;
        await _db.SaveChangesAsync(ct);

        return Ok(new { exists = true, schemaVersion = version, payload = merged });
    }

    private string? UserId()
    {
        return User.FindFirstValue(ClaimTypes.NameIdentifier)
            ?? User.FindFirstValue("sub");
    }

    private static JsonObject Normalize(JsonElement body)
    {
        if (body.ValueKind == JsonValueKind.Object
            && body.TryGetProperty("payload", out var nested)
            && nested.ValueKind == JsonValueKind.Object)
        {
            return JsonNode.Parse(nested.GetRawText()) as JsonObject ?? new JsonObject();
        }

        if (body.ValueKind == JsonValueKind.Object)
        {
            return JsonNode.Parse(body.GetRawText()) as JsonObject ?? new JsonObject();
        }

        return new JsonObject();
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
