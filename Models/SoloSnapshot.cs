using System.Text.Json;

namespace TodoApi.Models;

public class SoloSnapshot
{
    public string UserId { get; set; } = string.Empty;
    public int SchemaVersion { get; set; } = 1;
    public JsonDocument Payload { get; set; } = JsonDocument.Parse("{}");
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    public bool HasData { get; set; }
}
