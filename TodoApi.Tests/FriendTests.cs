using System.Text.Json.Nodes;
using TodoApi.Controllers;
using TodoApi.Models;
using TodoApi.Solo;
using Xunit;

namespace TodoApi.Tests;

public class FriendTests
{
    private static JsonObject Payload() => (JsonObject)JsonNode.Parse("""
        {
          "pomodoros": [
            {"startTime":"2026-08-20T10:00:00Z","durationMinutes":25,"project_name":"Alpha"}
          ],
          "workouts": [
            {"startTime":"2026-08-21T10:00:00Z","durationMinutes":40,"routineName":"Push"}
          ]
        }
        """)!;

    [Fact]
    public void DefaultFriendship_SharesFocusAndWorkouts()
    {
        var progress = GuildProgressReader.Read(Payload(), ShareFilter.From(new Friendship()));
        Assert.Equal(2, progress.TotalSessions);
        Assert.Equal(65, progress.TotalMinutes);
        Assert.Equal("workout", progress.Entries[0].Type);
    }

    [Fact]
    public void FriendshipToggles_FilterEachKind()
    {
        var noWorkouts = GuildProgressReader.Read(
            Payload(),
            ShareFilter.From(new Friendship { ShareWorkoutSessions = false }));
        Assert.All(noWorkouts.Entries, e => Assert.Equal("focus", e.Type));

        var nothing = GuildProgressReader.Read(
            Payload(),
            ShareFilter.From(new Friendship { ShareFocusSessions = false, ShareWorkoutSessions = false }));
        Assert.Empty(nothing.Entries);
    }

    [Theory]
    [InlineData("abcd2345", "ABCD2345")]
    [InlineData("  ABCD-2345 ", "ABCD2345")]
    [InlineData("https://apinet.l.l0l.in/f/ABCD2345", "ABCD2345")]
    [InlineData("http://localhost:5292/f/abcd2345/", "ABCD2345")]
    [InlineData("https://example.com/whatever?code=xyz98765", "XYZ98765")]
    [InlineData("", "")]
    public void NormalizeCode_AcceptsCodesAndLinks(string raw, string expected)
    {
        Assert.Equal(expected, FriendController.NormalizeCode(raw));
    }
}
