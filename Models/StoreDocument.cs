namespace TodoApi.Models;

/// One schemaless JSON document in the dev key/document store
/// (json-server style, same API as springbackend's /api/store).
/// [Data] holds the client's JSON object; the _id / _createdAt / _updatedAt
/// meta fields are never stored inside it, only added to responses.
public class StoreDocument
{
    public Guid Id { get; set; } = Guid.NewGuid();

    /// Logical collection name, e.g. "notes" or "设置".
    public string Collection { get; set; } = string.Empty;

    /// JSON object text, stored as jsonb.
    public string Data { get; set; } = "{}";

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}
