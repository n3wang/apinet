using System.Globalization;
using System.Text.Json.Nodes;

namespace TodoApi.Solo;

public static class SoloSnapshotMerger
{
    private static readonly HashSet<string> KnownTopLevel =
    [
        "schemaVersion", "installId", "updatedAt",
        "settings", "progress", "projects", "pomodoros", "workouts", "earnedCardIds",
        "journalEntries"
    ];

    public static JsonObject Merge(JsonNode? existingNode, JsonNode? incomingNode)
    {
        var existing = existingNode as JsonObject ?? new JsonObject();
        var incoming = incomingNode as JsonObject ?? new JsonObject();
        var result = CloneObject(existing);

        MergeDocument("settings", result, incoming);
        MergeProgress(result, incoming);
        MergeListByClientId("projects", result, incoming);
        MergeListByClientId("pomodoros", result, incoming);
        MergeListByClientId("workouts", result, incoming);
        MergeListByClientId("journalEntries", result, incoming);
        UnionStringIds("earnedCardIds", result, incoming);
        RecomputeProgressFromPomodoros(result);

        foreach (var prop in incoming)
        {
            if (KnownTopLevel.Contains(prop.Key))
            {
                continue;
            }

            result[prop.Key] = prop.Value?.DeepClone();
        }

        if (incoming["schemaVersion"] != null)
        {
            result["schemaVersion"] = incoming["schemaVersion"]!.DeepClone();
        }
        else if (result["schemaVersion"] == null)
        {
            result["schemaVersion"] = 1;
        }

        if (incoming["installId"] != null)
        {
            result["installId"] = incoming["installId"]!.DeepClone();
        }

        result["updatedAt"] = DateTime.UtcNow.ToString("o");
        return result;
    }

    private static void MergeDocument(string key, JsonObject result, JsonObject incoming)
    {
        if (incoming[key] is not JsonObject incomingDoc)
        {
            return;
        }

        var existingDoc = result[key] as JsonObject ?? new JsonObject();
        if (PreferIncoming(existingDoc, incomingDoc))
        {
            result[key] = CloneObject(incomingDoc);
        }
        else
        {
            var merged = CloneObject(existingDoc);
            foreach (var prop in incomingDoc)
            {
                if (!merged.ContainsKey(prop.Key))
                {
                    merged[prop.Key] = prop.Value?.DeepClone();
                }
            }

            result[key] = merged;
        }
    }

    /// Wallet fields take the max across devices so one device cannot rewind
    /// another. Session totals are then recomputed from the unioned pomodoro list.
    private static void MergeProgress(JsonObject result, JsonObject incoming)
    {
        if (incoming["progress"] is not JsonObject incomingDoc)
        {
            return;
        }

        var existingDoc = result["progress"] as JsonObject ?? new JsonObject();
        var merged = CloneObject(existingDoc);
        foreach (var prop in incomingDoc)
        {
            if (!merged.ContainsKey(prop.Key))
            {
                merged[prop.Key] = prop.Value?.DeepClone();
            }
        }

        MaxInt(merged, incomingDoc, "availablePoints");
        MaxInt(merged, incomingDoc, "totalPointsEarned");
        MaxInt(merged, incomingDoc, "totalPointsSpent");
        MaxInt(merged, incomingDoc, "totalPomodoroSessions");
        MaxInt(merged, incomingDoc, "currentStreak");
        MaxInt(merged, incomingDoc, "longestStreak");
        merged["updatedAt"] = PreferIncoming(existingDoc, incomingDoc)
            ? incomingDoc["updatedAt"]?.DeepClone()
            : existingDoc["updatedAt"]?.DeepClone();
        result["progress"] = merged;
    }

    private static void RecomputeProgressFromPomodoros(JsonObject result)
    {
        var pomodoros = EnumerateObjects(result["pomodoros"]).ToList();
        if (pomodoros.Count == 0)
        {
            return;
        }

        var daily = new Dictionary<string, int>(StringComparer.Ordinal);
        var weekly = new Dictionary<string, int>(StringComparer.Ordinal);
        DateTime? last = null;
        var totalMinutes = 0;

        foreach (var pomodoro in pomodoros)
        {
            var start = ReadDate(pomodoro, "startTime") ?? ReadDate(pomodoro, "updatedAt");
            if (start != null)
            {
                var utc = DateTime.SpecifyKind(start.Value, DateTimeKind.Utc);
                var dayKey = utc.ToString("yyyy-MM-dd");
                daily[dayKey] = daily.GetValueOrDefault(dayKey) + 1;
                var weekKey = $"{ISOWeek.GetYear(utc)}_{ISOWeek.GetWeekOfYear(utc)}";
                weekly[weekKey] = weekly.GetValueOrDefault(weekKey) + 1;
                if (last == null || utc > last)
                {
                    last = utc;
                }
            }

            totalMinutes += ReadInt(pomodoro, "durationMinutes")
                ?? ReadInt(pomodoro, "minutes")
                ?? 0;
        }

        var progress = result["progress"] as JsonObject ?? new JsonObject();
        progress["totalPomodoroSessions"] = pomodoros.Count;
        progress["dailySessionCount"] = ToJsonObject(daily);
        progress["weeklyStats"] = ToJsonObject(weekly);
        if (last != null)
        {
            progress["lastSessionDate"] = last.Value.ToString("o");
        }

        var (current, longest) = ComputeStreaks(daily.Keys);
        progress["currentStreak"] = current;
        progress["longestStreak"] = Math.Max(longest, ReadInt(progress, "longestStreak") ?? 0);

        var earned = Math.Max(ReadInt(progress, "totalPointsEarned") ?? 0, totalMinutes);
        var spent = ReadInt(progress, "totalPointsSpent") ?? 0;
        progress["totalPointsEarned"] = earned;
        progress["availablePoints"] = Math.Max(0, earned - spent);
        result["progress"] = progress;
    }

    private static (int current, int longest) ComputeStreaks(IEnumerable<string> dayKeys)
    {
        var dates = dayKeys
            .Select(k => DateOnly.TryParse(k, out var d) ? d : (DateOnly?)null)
            .Where(d => d != null)
            .Select(d => d!.Value)
            .Distinct()
            .OrderBy(d => d)
            .ToList();
        if (dates.Count == 0)
        {
            return (0, 0);
        }

        var longest = 1;
        var run = 1;
        for (var i = 1; i < dates.Count; i++)
        {
            if (dates[i] == dates[i - 1].AddDays(1))
            {
                run++;
                longest = Math.Max(longest, run);
            }
            else
            {
                run = 1;
            }
        }

        var current = 1;
        for (var i = dates.Count - 1; i > 0; i--)
        {
            if (dates[i] == dates[i - 1].AddDays(1))
            {
                current++;
            }
            else
            {
                break;
            }
        }

        return (current, Math.Max(longest, current));
    }

    private static void MergeListByClientId(string key, JsonObject result, JsonObject incoming)
    {
        var map = new Dictionary<string, JsonObject>(StringComparer.Ordinal);
        foreach (var item in EnumerateObjects(result[key]))
        {
            var id = ClientId(item) ?? SyntheticClientId(item);
            map[id] = CloneObject(item);
            map[id]["clientId"] ??= id;
        }

        foreach (var item in EnumerateObjects(incoming[key]))
        {
            var id = ClientId(item) ?? SyntheticClientId(item);

            if (!map.TryGetValue(id, out var existing))
            {
                var clone = CloneObject(item);
                clone["clientId"] ??= id;
                map[id] = clone;
                continue;
            }

            map[id] = PreferIncoming(existing, item) ? CloneObject(item) : existing;
        }

        var arr = new JsonArray();
        foreach (var value in map.Values)
        {
            arr.Add(value);
        }

        result[key] = arr;
    }

    private static void UnionStringIds(string key, JsonObject result, JsonObject incoming)
    {
        var set = new HashSet<string>(StringComparer.Ordinal);
        foreach (var id in EnumerateStrings(result[key]))
        {
            set.Add(id);
        }

        foreach (var id in EnumerateStrings(incoming[key]))
        {
            set.Add(id);
        }

        var arr = new JsonArray();
        foreach (var id in set.OrderBy(x => x, StringComparer.Ordinal))
        {
            arr.Add(id);
        }

        result[key] = arr;
    }

    private static void MaxInt(JsonObject target, JsonObject incoming, string key)
    {
        var a = ReadInt(target, key) ?? 0;
        var b = ReadInt(incoming, key) ?? 0;
        target[key] = Math.Max(a, b);
    }

    private static JsonObject ToJsonObject(Dictionary<string, int> map)
    {
        var obj = new JsonObject();
        foreach (var (k, v) in map.OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            obj[k] = v;
        }

        return obj;
    }

    private static int? ReadInt(JsonObject obj, string key)
    {
        if (obj[key] is not JsonValue v)
        {
            return null;
        }

        if (v.TryGetValue<int>(out var i))
        {
            return i;
        }

        if (v.TryGetValue<long>(out var l))
        {
            return (int)l;
        }

        if (v.TryGetValue<double>(out var d))
        {
            return (int)d;
        }

        return int.TryParse(v.ToString(), out var parsed) ? parsed : null;
    }

    private static DateTime? ReadDate(JsonObject obj, string key)
    {
        if (obj[key] is JsonValue v && v.TryGetValue<string>(out var s)
            && DateTime.TryParse(s, out var parsed))
        {
            return parsed.ToUniversalTime();
        }

        return null;
    }

    private static bool PreferIncoming(JsonObject existing, JsonObject incoming)
    {
        var existingAt = ReadUpdatedAt(existing);
        var incomingAt = ReadUpdatedAt(incoming);
        if (incomingAt == null)
        {
            return existingAt == null;
        }

        if (existingAt == null)
        {
            return true;
        }

        return incomingAt >= existingAt;
    }

    private static DateTime? ReadUpdatedAt(JsonObject obj)
    {
        if (obj["updatedAt"] is JsonValue v && v.TryGetValue<string>(out var s)
            && DateTime.TryParse(s, out var parsed))
        {
            return parsed.ToUniversalTime();
        }

        return null;
    }

    private static string? ClientId(JsonObject obj)
    {
        return ReadString(obj, "clientId") ?? ReadString(obj, "id");
    }

    private static string SyntheticClientId(JsonObject obj)
    {
        var start = ReadDate(obj, "startTime") ?? ReadDate(obj, "updatedAt");
        var minutes = ReadInt(obj, "durationMinutes") ?? ReadInt(obj, "minutes") ?? 0;
        var project = ReadString(obj, "project_id") ?? "none";
        var stamp = start?.ToUniversalTime().ToString("o") ?? Guid.NewGuid().ToString("n");
        return $"pomo_{stamp}_{project}_{minutes}";
    }

    private static string? ReadString(JsonObject obj, string key)
    {
        if (obj[key] is JsonValue v && v.TryGetValue<string>(out var s) && !string.IsNullOrWhiteSpace(s))
        {
            return s;
        }

        return null;
    }

    private static IEnumerable<JsonObject> EnumerateObjects(JsonNode? node)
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

    private static IEnumerable<string> EnumerateStrings(JsonNode? node)
    {
        if (node is not JsonArray arr)
        {
            yield break;
        }

        foreach (var item in arr)
        {
            if (item is JsonValue v && v.TryGetValue<string>(out var s) && !string.IsNullOrWhiteSpace(s))
            {
                yield return s;
            }
        }
    }

    private static JsonObject CloneObject(JsonObject source)
    {
        return source.DeepClone().AsObject();
    }
}
