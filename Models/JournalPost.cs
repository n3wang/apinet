namespace TodoApi.Models;

/// A journal entry the author published to friends. The app stays the source
/// of truth (offline-first); this is an idempotent copy keyed by the app's
/// own entry id ([ClientId]). Media bytes live in [JournalPostMedia] so list
/// queries never load them.
public class JournalPost
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string UserId { get; set; } = string.Empty;
    public string ClientId { get; set; } = string.Empty;

    /// text | image | audio
    public string Type { get; set; } = "text";
    public string? Text { get; set; }
    public int? DurationMs { get; set; }
    public string? MediaContentType { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UploadedAt { get; set; } = DateTime.UtcNow;
}

public class JournalPostMedia
{
    public Guid PostId { get; set; }
    public byte[] Bytes { get; set; } = [];
}
