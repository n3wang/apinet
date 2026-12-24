using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using TodoApi.Models;

namespace TodoApi.Services;

/// Pure helpers for the JSON document store (validation, sanitizing,
/// response shaping), kept separate from the controller so they are testable.
public static partial class StoreDocuments
{
    public const string IdKey = "_id";
    public const string CreatedAtKey = "_createdAt";
    public const string UpdatedAtKey = "_updatedAt";

    private static readonly HashSet<string> ReservedKeys = [IdKey, CreatedAtKey, UpdatedAtKey];

    /// Letters (any script), numbers, underscore, hyphen; 1–100 chars.
    [GeneratedRegex(@"^[\p{L}\p{N}_-]{1,100}$")]
    private static partial Regex CollectionNamePattern();

    public static bool IsValidCollection(string? collection) =>
        !string.IsNullOrWhiteSpace(collection) && CollectionNamePattern().IsMatch(collection);

    public const string InvalidCollectionMessage =
        "Invalid collection name: use 1–100 letters (any language), numbers, _ or -";

    /// Returns a detached copy of [body] without reserved meta keys,
    /// or null when the body is not a JSON object.
    public static JsonObject? Sanitize(JsonNode? body)
    {
        if (body is not JsonObject obj)
        {
            return null;
        }

        var clean = new JsonObject();
        foreach (var (key, value) in obj)
        {
            if (ReservedKeys.Contains(key))
            {
                continue;
            }
            clean[key] = value?.DeepClone();
        }
        return clean;
    }

    /// Shallow merge: top-level keys in [patch] replace those in [existing].
    public static JsonObject Merge(JsonObject existing, JsonObject patch)
    {
        var merged = (JsonObject)existing.DeepClone();
        foreach (var (key, value) in patch)
        {
            merged[key] = value?.DeepClone();
        }
        return merged;
    }

    public static JsonObject ParseData(string data) =>
        JsonNode.Parse(string.IsNullOrWhiteSpace(data) ? "{}" : data) as JsonObject ?? new JsonObject();

    public static JsonObject ToResponse(StoreDocument doc)
    {
        var response = Sanitize(ParseData(doc.Data)) ?? new JsonObject();
        response[IdKey] = doc.Id.ToString();
        response[CreatedAtKey] = FormatUtc(doc.CreatedAt);
        response[UpdatedAtKey] = FormatUtc(doc.UpdatedAt);
        return response;
    }

    private static string FormatUtc(DateTime value) =>
        DateTime.SpecifyKind(value, DateTimeKind.Utc).ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'");
}
