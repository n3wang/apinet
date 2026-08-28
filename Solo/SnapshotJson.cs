using System.Text.Json.Nodes;

namespace TodoApi.Solo;

/// Small JSON-node helpers shared by anything that reads a `SoloSnapshot`
/// payload at request time (public profile, guild progress).
public static class SnapshotJson
{
    public static IEnumerable<JsonObject> AsObjects(JsonNode? node)
    {
        if (node is not JsonArray arr)
        {
            yield break;
        }

        foreach (var item in arr)
        {
            if (item is JsonObject obj)
            {
                yield return obj;
            }
        }
    }

    public static bool? GetBool(JsonObject obj, string key)
    {
        if (obj[key] is JsonValue v && v.TryGetValue<bool>(out var b))
        {
            return b;
        }

        return null;
    }

    public static string? GetString(JsonObject obj, string key)
    {
        if (obj[key] is JsonValue v && v.TryGetValue<string>(out var s) && !string.IsNullOrWhiteSpace(s))
        {
            return s;
        }

        return null;
    }

    public static int GetInt(JsonObject obj, string key)
    {
        if (obj[key] is not JsonValue v)
        {
            return 0;
        }

        if (v.TryGetValue<int>(out var i))
        {
            return i;
        }

        if (v.TryGetValue<double>(out var d))
        {
            return (int)d;
        }

        return 0;
    }
}
