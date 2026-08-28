using System.Text.Json.Nodes;
using TodoApi.Models;
using static TodoApi.Solo.SnapshotJson;

namespace TodoApi.Solo;

public record GuildActivityEntry(string Type, string? Date, int Minutes, string? ProjectName);

public record GuildMemberProgress(int TotalMinutes, int TotalSessions, List<GuildActivityEntry> Entries);

/// Derives a guild member's shareable activity straight from their already
/// synced `SoloSnapshot` payload, filtered by their per-guild
/// [GuildMembership] sharing config — mirrors the filtering
/// `Controllers/PublicProfileController.cs` does for the public profile
/// page, just keyed off different settings. No progress data is stored
/// separately for guilds; it's always derived at read time.
public static class GuildProgressReader
{
    public static GuildMemberProgress Read(JsonObject? payload, GuildMembership membership)
    {
        if (payload == null)
        {
            return new GuildMemberProgress(0, 0, []);
        }

        var sharedProjectNames = new HashSet<string>(membership.SharedProjectNames, StringComparer.Ordinal);

        bool IsProjectShared(string? projectName) =>
            string.IsNullOrWhiteSpace(projectName)
                || membership.ShareAllProjects
                || sharedProjectNames.Contains(projectName);

        var entries = new List<GuildActivityEntry>();

        if (membership.ShareFocusSessions)
        {
            foreach (var pomodoro in AsObjects(payload["pomodoros"]))
            {
                var projectName = GetString(pomodoro, "project_name");
                if (!IsProjectShared(projectName))
                {
                    continue;
                }

                entries.Add(new GuildActivityEntry(
                    "focus",
                    GetString(pomodoro, "startTime"),
                    GetInt(pomodoro, "durationMinutes"),
                    projectName));
            }
        }

        if (membership.ShareWorkoutSessions)
        {
            foreach (var workout in AsObjects(payload["workouts"]))
            {
                entries.Add(new GuildActivityEntry(
                    "workout",
                    GetString(workout, "startTime"),
                    GetInt(workout, "durationMinutes"),
                    GetString(workout, "routineName")));
            }
        }

        entries = entries.OrderByDescending(e => e.Date, StringComparer.Ordinal).ToList();

        return new GuildMemberProgress(
            entries.Sum(e => e.Minutes),
            entries.Count,
            entries);
    }
}
