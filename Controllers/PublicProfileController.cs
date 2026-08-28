using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TodoApi.Data;
using TodoApi.Solo;
using static TodoApi.Solo.SnapshotJson;

namespace TodoApi.Controllers;

[ApiController]
[Route("api/public")]
public class PublicProfileController : ControllerBase
{
    private readonly TodoContext _db;

    public PublicProfileController(TodoContext db)
    {
        _db = db;
    }

    private record SessionDto(string Type, string? Date, int Minutes, string? ProjectName);
    private record JournalDto(string Type, string? Date, string? Text, string? ProjectName);

    [HttpGet("{handle}")]
    public async Task<IActionResult> GetProfile(string handle, CancellationToken ct)
    {
        var normalized = (handle ?? string.Empty).Trim().ToLowerInvariant();
        var profile = await _db.PublicProfiles
            .FirstOrDefaultAsync(p => p.Handle == normalized, ct);
        if (profile == null)
        {
            return NotFound();
        }

        var snapshot = await _db.SoloSnapshots.FindAsync([profile.UserId], ct);
        if (snapshot is not { HasData: true })
        {
            return NotFound();
        }

        var payload = JsonNode.Parse(snapshot.Payload.RootElement.GetRawText()) as JsonObject;
        var settings = payload?["settings"] as JsonObject;
        if (settings == null || GetBool(settings, "publicProfileEnabled") != true)
        {
            return NotFound();
        }

        var shareNonProjectSessions = GetBool(settings, "shareNonProjectSessions") == true;
        var shareJournalText = GetBool(settings, "shareJournalText") == true;

        var sharedProjectNames = new HashSet<string>(StringComparer.Ordinal);
        foreach (var project in AsObjects(payload!["projects"]))
        {
            if (GetBool(project, "shareProgress") == true)
            {
                var name = GetString(project, "name");
                if (!string.IsNullOrWhiteSpace(name))
                {
                    sharedProjectNames.Add(name);
                }
            }
        }

        bool IsProjectShared(string? projectName) =>
            !string.IsNullOrWhiteSpace(projectName)
                ? sharedProjectNames.Contains(projectName)
                : shareNonProjectSessions;

        var sessions = new List<SessionDto>();
        foreach (var pomodoro in AsObjects(payload["pomodoros"]))
        {
            var projectName = GetString(pomodoro, "project_name");
            if (!IsProjectShared(projectName))
            {
                continue;
            }

            sessions.Add(new SessionDto(
                "focus",
                GetString(pomodoro, "startTime"),
                GetInt(pomodoro, "durationMinutes"),
                projectName));
        }

        foreach (var workout in AsObjects(payload["workouts"]))
        {
            // Workouts aren't linked to a project — always follow the
            // non-project sharing toggle.
            if (!shareNonProjectSessions)
            {
                continue;
            }

            sessions.Add(new SessionDto(
                "workout",
                GetString(workout, "startTime"),
                GetInt(workout, "durationMinutes"),
                GetString(workout, "routineName")));
        }

        sessions = sessions.OrderByDescending(s => s.Date, StringComparer.Ordinal).ToList();

        var journal = new List<JournalDto>();
        if (shareJournalText)
        {
            foreach (var entry in AsObjects(payload["journalEntries"]))
            {
                var entryType = GetString(entry, "type");
                if (entryType is not ("text" or "session" or "quote"))
                {
                    continue;
                }

                var projectName = GetString(entry, "projectName");
                if (!IsProjectShared(projectName))
                {
                    continue;
                }

                journal.Add(new JournalDto(
                    entryType,
                    GetString(entry, "createdAt"),
                    GetString(entry, "text"),
                    projectName));
            }

            journal = journal.OrderByDescending(j => j.Date, StringComparer.Ordinal).ToList();
        }

        var stats = new
        {
            totalSessions = sessions.Count,
            totalMinutes = sessions.Sum(s => s.Minutes),
            currentStreak = ComputeCurrentStreak(sessions.Select(s => s.Date)),
        };

        return Ok(new
        {
            displayName = string.IsNullOrWhiteSpace(profile.DisplayName) ? profile.Handle : profile.DisplayName,
            handle = profile.Handle,
            stats,
            sessions,
            journal,
        });
    }

    private static int ComputeCurrentStreak(IEnumerable<string?> dates)
    {
        var days = new SortedSet<DateOnly>();
        foreach (var raw in dates)
        {
            if (raw != null && DateTime.TryParse(raw, out var parsed))
            {
                days.Add(DateOnly.FromDateTime(parsed));
            }
        }

        if (days.Count == 0)
        {
            return 0;
        }

        var ordered = days.Reverse().ToList();
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        if (ordered[0] != today && ordered[0] != today.AddDays(-1))
        {
            return 0;
        }

        var streak = 1;
        for (var i = 1; i < ordered.Count; i++)
        {
            if (ordered[i - 1].AddDays(-1) == ordered[i])
            {
                streak++;
            }
            else
            {
                break;
            }
        }

        return streak;
    }
}
