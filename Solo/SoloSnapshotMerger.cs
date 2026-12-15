using System.Globalization;
using System.Text.Json.Nodes;

namespace TodoApi.Solo;

/// Merges one device's snapshot (full or partial) into the stored one.
///
/// Each top-level key follows a merge rule (see [Rules]). Keys without a rule
/// are inferred from their shape, so a new client collection syncs without a
/// server change:
///   - array of objects with "clientId"/"id" → <see cref="MergeRule.ObjectList"/>
///   - object                                 → <see cref="MergeRule.Document"/>
///   - anything else                          → incoming replaces existing
///
/// Objects (documents and list items) merge with <see cref="MergeObject"/>:
/// per-field last-writer-wins when either side carries "fieldUpdatedAt",
/// otherwise whole-object last-writer-wins on "updatedAt". Either way, keys
/// only one side knows are kept, so an older app version never erases fields
/// it doesn't understand.
public static class SoloSnapshotMerger
{
    public enum MergeRule
    {
        Document,
        ObjectList,
        StringSet,
        Progress,
    }

    public const string UpdatedAtKey = "updatedAt";
    public const string FieldUpdatedAtKey = "fieldUpdatedAt";

    public static readonly IReadOnlyDictionary<string, MergeRule> Rules =
        new Dictionary<string, MergeRule>(StringComparer.Ordinal)
        {
            ["settings"] = MergeRule.Document,
            ["progress"] = MergeRule.Progress,
            ["projects"] = MergeRule.ObjectList,
            ["pomodoros"] = MergeRule.ObjectList,
            ["workouts"] = MergeRule.ObjectList,
            ["journalEntries"] = MergeRule.ObjectList,
            ["earnedCardIds"] = MergeRule.StringSet,
        };

    /// Envelope keys: not data, handled explicitly.
    private static readonly HashSet<string> EnvelopeKeys =
        ["schemaVersion", "installId", UpdatedAtKey];

    /// Envelope keys that change on every write without being user data;
    /// ignored when deciding whether a merge changed anything.
    private static readonly HashSet<string> VolatileKeys = ["installId", UpdatedAtKey];

    public static JsonObject Merge(JsonNode? existingNode, JsonNode? incomingNode)
    {
        var existing = existingNode as JsonObject ?? new JsonObject();
        var incoming = incomingNode as JsonObject ?? new JsonObject();
        var result = CloneObject(existing);

        foreach (var (key, value) in incoming)
        {
            if (EnvelopeKeys.Contains(key))
            {
                continue;
            }

            switch (RuleFor(key, value))
            {
                case MergeRule.Document:
                    MergeDocument(key, result, incoming);
                    break;
                case MergeRule.ObjectList:
                    MergeListByClientId(key, result, incoming);
                    break;
                case MergeRule.StringSet:
                    UnionStringIds(key, result, incoming);
                    break;
                case MergeRule.Progress:
                    MergeProgress(result, incoming);
                    break;
                default:
                    result[key] = value?.DeepClone();
                    break;
            }
        }

        RecomputeProgressFromPomodoros(result);

        var existingVersion = ReadInt(existing, "schemaVersion") ?? 1;
        var incomingVersion = ReadInt(incoming, "schemaVersion") ?? 1;
        result["schemaVersion"] = Math.Max(existingVersion, incomingVersion);

        if (incoming["installId"] != null)
        {
            result["installId"] = incoming["installId"]!.DeepClone();
        }

        result[UpdatedAtKey] = DateTime.UtcNow.ToString("o");
        return result;
    }

    /// True when [a] and [b] hold the same data (envelope noise ignored).
    /// Used to skip no-op writes so the stored version only moves on real change.
    public static bool SameContent(JsonNode? a, JsonNode? b)
    {
        return JsonNode.DeepEquals(WithoutVolatile(a), WithoutVolatile(b));
    }

    /// The parts of [merged] that differ from what the device sent in
    /// [incoming]: entries the server resolved differently (another device
    /// won, the server recomputed, or kept fields the device didn't send).
    /// A device whose state already equals the stored base only needs these.
    public static JsonObject Corrections(JsonObject merged, JsonObject incoming)
    {
        var corrections = new JsonObject();
        foreach (var (key, value) in incoming)
        {
            if (EnvelopeKeys.Contains(key))
            {
                continue;
            }

            var mergedValue = merged[key];
            if (value is JsonArray incomingList && mergedValue is JsonArray mergedList
                && RuleFor(key, value) == MergeRule.ObjectList)
            {
                var mergedById = new Dictionary<string, JsonObject>(StringComparer.Ordinal);
                foreach (var item in EnumerateObjects(mergedList))
                {
                    mergedById[ClientId(item) ?? SyntheticClientId(item)] = item;
                }

                var changed = new JsonArray();
                foreach (var item in EnumerateObjects(incomingList))
                {
                    var id = ClientId(item) ?? SyntheticClientId(item);
                    if (mergedById.TryGetValue(id, out var resolved) && !SameIgnoringClientId(resolved, item))
                    {
                        changed.Add(resolved.DeepClone());
                    }
                }

                if (changed.Count > 0)
                {
                    corrections[key] = changed;
                }
            }
            else if (!JsonNode.DeepEquals(mergedValue, value))
            {
                corrections[key] = mergedValue?.DeepClone();
            }
        }

        // Progress is recomputed from the merged history, so it may change
        // even when the device didn't send it.
        if (merged["progress"] is JsonObject progress
            && !corrections.ContainsKey("progress")
            && !JsonNode.DeepEquals(progress, incoming["progress"]))
        {
            corrections["progress"] = progress.DeepClone();
        }

        return corrections;
    }

    private static MergeRule? RuleFor(string key, JsonNode? value)
    {
        if (Rules.TryGetValue(key, out var rule))
        {
            return rule;
        }

        return value switch
        {
            JsonObject => MergeRule.Document,
            JsonArray arr when arr.Count > 0 && arr.All(i => i is JsonObject o && ClientId(o) != null)
                => MergeRule.ObjectList,
            _ => null,
        };
    }

    private static void MergeDocument(string key, JsonObject result, JsonObject incoming)
    {
        if (incoming[key] is not JsonObject incomingDoc)
        {
            return;
        }

        result[key] = result[key] is JsonObject existingDoc
            ? MergeObject(existingDoc, incomingDoc)
            : CloneObject(incomingDoc);
    }

    /// Merges two versions of one object (a settings document, a project…).
    ///
    /// With "fieldUpdatedAt" on either side, each field is decided on its own
    /// stamp (falling back to the object's "updatedAt"), so concurrent edits
    /// to different fields both survive. Without it, the newer "updatedAt"
    /// wins the fields it sends. Keys only one side has are always kept.
    public static JsonObject MergeObject(JsonObject existing, JsonObject incoming)
    {
        var existingFields = existing[FieldUpdatedAtKey] as JsonObject;
        var incomingFields = incoming[FieldUpdatedAtKey] as JsonObject;
        var existingAt = ReadUpdatedAt(existing);
        var incomingAt = ReadUpdatedAt(incoming);
        var result = CloneObject(existing);

        if (existingFields == null && incomingFields == null)
        {
            if (!PreferIncoming(existing, incoming))
            {
                return result;
            }

            foreach (var (key, value) in incoming)
            {
                result[key] = value?.DeepClone();
            }

            return result;
        }

        var fieldStamps = existingFields != null ? CloneObject(existingFields) : new JsonObject();
        DateTime? newest = existingAt;
        foreach (var (key, value) in incoming)
        {
            if (key is UpdatedAtKey or FieldUpdatedAtKey)
            {
                continue;
            }

            var inAt = ReadStamp(incomingFields, key) ?? incomingAt;
            if (!existing.ContainsKey(key))
            {
                result[key] = value?.DeepClone();
                SetStamp(fieldStamps, key, inAt);
            }
            else
            {
                var exAt = ReadStamp(existingFields, key) ?? existingAt;
                if (Newer(inAt, exAt))
                {
                    result[key] = value?.DeepClone();
                    SetStamp(fieldStamps, key, inAt);
                }
                else
                {
                    SetStamp(fieldStamps, key, exAt);
                }
            }

            if (inAt != null && (newest == null || inAt > newest))
            {
                newest = inAt;
            }
        }

        result[FieldUpdatedAtKey] = fieldStamps;
        if (newest != null)
        {
            result[UpdatedAtKey] = newest.Value.ToString("o");
        }

        return result;
    }

    /// Incoming wins ties and wins when neither side has a stamp (legacy data).
    private static bool Newer(DateTime? incoming, DateTime? existing)
    {
        if (incoming == null)
        {
            return existing == null;
        }

        return existing == null || incoming >= existing;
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

            map[id] = MergeObject(existing, item);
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

    private static DateTime? ReadStamp(JsonObject? stamps, string key)
    {
        if (stamps?[key] is JsonValue v && v.TryGetValue<string>(out var s)
            && DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var parsed))
        {
            return parsed;
        }

        return null;
    }

    private static void SetStamp(JsonObject stamps, string key, DateTime? at)
    {
        if (at != null)
        {
            stamps[key] = at.Value.ToString("o");
        }
    }

    private static JsonNode? WithoutVolatile(JsonNode? node)
    {
        if (node is not JsonObject obj)
        {
            return node;
        }

        var copy = CloneObject(obj);
        foreach (var key in VolatileKeys)
        {
            copy.Remove(key);
        }

        return copy;
    }

    private static bool SameIgnoringClientId(JsonObject resolved, JsonObject sent)
    {
        if (JsonNode.DeepEquals(resolved, sent))
        {
            return true;
        }

        if (sent.ContainsKey("clientId") || !resolved.ContainsKey("clientId"))
        {
            return false;
        }

        var copy = CloneObject(resolved);
        copy.Remove("clientId");
        return JsonNode.DeepEquals(copy, sent);
    }

    private static DateTime? ReadUpdatedAt(JsonObject obj) => ReadStamp(obj, UpdatedAtKey);

    internal static string? ClientId(JsonObject obj)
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
