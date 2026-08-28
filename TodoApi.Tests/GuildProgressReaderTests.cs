using System.Text.Json.Nodes;
using TodoApi.Models;
using TodoApi.Solo;
using Xunit;

namespace TodoApi.Tests;

public class GuildProgressReaderTests
{
    private static JsonObject Payload(string json) => (JsonObject)JsonNode.Parse(json)!;

    private static GuildMembership Membership(
        bool shareAllProjects = true,
        List<string>? sharedProjectNames = null,
        bool shareFocusSessions = true,
        bool shareWorkoutSessions = true)
    {
        return new GuildMembership
        {
            GuildId = Guid.NewGuid(),
            UserId = "u1",
            DisplayName = "Alice",
            ShareAllProjects = shareAllProjects,
            SharedProjectNames = sharedProjectNames ?? [],
            ShareFocusSessions = shareFocusSessions,
            ShareWorkoutSessions = shareWorkoutSessions,
        };
    }

    [Fact]
    public void ShareAllProjects_IncludesEveryProjectAndNonProjectSessions()
    {
        var payload = Payload("""
            {
              "pomodoros": [
                {"startTime":"2026-08-20T10:00:00Z","durationMinutes":25,"project_name":"Alpha"},
                {"startTime":"2026-08-21T10:00:00Z","durationMinutes":10,"project_name":null}
              ]
            }
            """);
        var progress = GuildProgressReader.Read(payload, Membership());
        Assert.Equal(2, progress.TotalSessions);
        Assert.Equal(35, progress.TotalMinutes);
    }

    [Fact]
    public void ShareSomeProjects_OnlyIncludesListedProjectsPlusNonProject()
    {
        var payload = Payload("""
            {
              "pomodoros": [
                {"startTime":"2026-08-20T10:00:00Z","durationMinutes":25,"project_name":"Alpha"},
                {"startTime":"2026-08-20T11:00:00Z","durationMinutes":15,"project_name":"Beta"},
                {"startTime":"2026-08-21T10:00:00Z","durationMinutes":10,"project_name":null}
              ]
            }
            """);
        var membership = Membership(shareAllProjects: false, sharedProjectNames: ["Alpha"]);
        var progress = GuildProgressReader.Read(payload, membership);
        Assert.Equal(2, progress.TotalSessions);
        Assert.Equal(35, progress.TotalMinutes);
        Assert.DoesNotContain(progress.Entries, e => e.ProjectName == "Beta");
    }

    [Fact]
    public void ShareFocusSessionsOff_ExcludesPomodorosEntirely()
    {
        var payload = Payload("""
            {"pomodoros":[{"startTime":"2026-08-20T10:00:00Z","durationMinutes":25,"project_name":"Alpha"}]}
            """);
        var progress = GuildProgressReader.Read(payload, Membership(shareFocusSessions: false));
        Assert.Empty(progress.Entries);
    }

    [Fact]
    public void ShareWorkoutSessionsOff_ExcludesWorkouts()
    {
        var payload = Payload("""
            {"workouts":[{"startTime":"2026-08-20T10:00:00Z","durationMinutes":40,"routineName":"Leg day"}]}
            """);
        var progress = GuildProgressReader.Read(payload, Membership(shareWorkoutSessions: false));
        Assert.Empty(progress.Entries);
    }

    [Fact]
    public void NullPayload_ReturnsEmptyProgress()
    {
        var progress = GuildProgressReader.Read(null, Membership());
        Assert.Equal(0, progress.TotalMinutes);
        Assert.Equal(0, progress.TotalSessions);
        Assert.Empty(progress.Entries);
    }
}
