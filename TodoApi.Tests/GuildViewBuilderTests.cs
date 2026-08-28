using System.Text.Json.Nodes;
using TodoApi.Models;
using TodoApi.Solo;
using Xunit;

namespace TodoApi.Tests;

public class GuildViewBuilderTests
{
    [Fact]
    public void RanksMembersByTotalMinutesDescending_AndFlagsCurrentUser()
    {
        var memberships = new List<GuildMembership>
        {
            new() { UserId = "u1", DisplayName = "Alice", ShareAllProjects = true, ShareFocusSessions = true },
            new() { UserId = "u2", DisplayName = "Bob", ShareAllProjects = true, ShareFocusSessions = true },
        };
        var payloads = new Dictionary<string, JsonObject?>
        {
            ["u1"] = (JsonObject)JsonNode.Parse("""
                {"pomodoros":[{"startTime":"2026-08-20T10:00:00Z","durationMinutes":10}]}
                """)!,
            ["u2"] = (JsonObject)JsonNode.Parse("""
                {"pomodoros":[{"startTime":"2026-08-20T10:00:00Z","durationMinutes":50}]}
                """)!,
        };

        var (ranking, _) = GuildViewBuilder.Build(memberships, payloads, [], currentUserId: "u1");

        Assert.Equal("Bob", ranking[0].DisplayName);
        Assert.Equal(50, ranking[0].TotalMinutes);
        Assert.False(ranking[0].IsMe);
        Assert.Equal("Alice", ranking[1].DisplayName);
        Assert.True(ranking[1].IsMe);
    }

    [Fact]
    public void MergesActivityAndPosts_NewestFirst()
    {
        var memberships = new List<GuildMembership>
        {
            new() { UserId = "u1", DisplayName = "Alice", ShareAllProjects = true, ShareFocusSessions = true },
        };
        var payloads = new Dictionary<string, JsonObject?>
        {
            ["u1"] = (JsonObject)JsonNode.Parse("""
                {"pomodoros":[{"startTime":"2026-08-20T10:00:00Z","durationMinutes":10}]}
                """)!,
        };
        var posts = new List<GuildPost>
        {
            new() { DisplayName = "Alice", Text = "Pushed through a rough one", CreatedAt = new DateTime(2026, 8, 21, 0, 0, 0, DateTimeKind.Utc) },
        };

        var (_, feed) = GuildViewBuilder.Build(memberships, payloads, posts, currentUserId: null);

        Assert.Equal(2, feed.Count);
        Assert.Equal("post", feed[0].Kind);
        Assert.Equal("activity", feed[1].Kind);
    }
}
