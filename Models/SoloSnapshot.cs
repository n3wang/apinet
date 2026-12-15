using System.Text.Json;

namespace TodoApi.Models;

public class SoloSnapshot
{
    public string UserId { get; set; } = string.Empty;
    public int SchemaVersion { get; set; } = 1;
    public JsonDocument Payload { get; set; } = JsonDocument.Parse("{}");
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    public bool HasData { get; set; }

    /// Postgres row version (xmin). Changes on every write: used as the
    /// snapshot's version / ETag and as an optimistic-concurrency token.
    public uint Version { get; set; }
}
