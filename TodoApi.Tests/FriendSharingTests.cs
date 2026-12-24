using System.Text.Json.Nodes;
using TodoApi.Controllers;
using TodoApi.Models;
using TodoApi.Solo;
using Xunit;

namespace TodoApi.Tests;

public class FriendSharingTests
{
    [Fact]
    public void PartialUpdate_ChangesOnlyTheFieldsSent()
    {
        var friendship = new Friendship { ShareFocusSessions = true, ShareWorkoutSessions = false, ShareJournal = false };

        var changed = new FriendController.UpdateSharingRequest { ShareJournal = true }.ApplyTo(friendship);

        Assert.True(changed);
        Assert.True(friendship.ShareJournal);
        Assert.True(friendship.ShareFocusSessions);
        Assert.False(friendship.ShareWorkoutSessions); // not sent → not reset to the default
    }

    [Fact]
    public void Update_WithSameValues_ReportsNoChange()
    {
        var friendship = new Friendship();
        var before = friendship.UpdatedAt;

        var changed = new FriendController.UpdateSharingRequest
        {
            ShareFocusSessions = friendship.ShareFocusSessions,
        }.ApplyTo(friendship);

        Assert.False(changed);
        Assert.Equal(before, friendship.UpdatedAt);
    }

    [Fact]
    public void EmptyRequest_ChangesNothing()
    {
        var friendship = new Friendship { ShareFocusSessions = false };

        Assert.False(new FriendController.UpdateSharingRequest().ApplyTo(friendship));
        Assert.False(friendship.ShareFocusSessions);
    }

    private static JsonObject Payload() => (JsonObject)JsonNode.Parse("""
        {
          "pomodoros": [{"startTime":"2026-12-01T10:00:00Z","durationMinutes":25,"project_name":"Secret novel"}],
          "workouts": [{"startTime":"2026-12-02T10:00:00Z","durationMinutes":40,"routineName":"Push"}]
        }
        """)!;

    [Fact]
    public void HiddenProjectNames_KeepSessionsButDropTheName()
    {
        var friendship = new Friendship { ShareProjectNames = false };

        var progress = GuildProgressReader.Read(Payload(), ShareFilter.From(friendship));

        var focus = progress.Entries.Single(e => e.Type == "focus");
        Assert.Null(focus.ProjectName);
        Assert.Equal(25, focus.Minutes);
        Assert.Equal(65, progress.TotalMinutes);
        Assert.Equal("Push", progress.Entries.Single(e => e.Type == "workout").ProjectName);
    }

    [Fact]
    public void ProjectNames_SharedByDefault()
    {
        var progress = GuildProgressReader.Read(Payload(), ShareFilter.From(new Friendship()));

        Assert.Equal("Secret novel", progress.Entries.Single(e => e.Type == "focus").ProjectName);
    }

    [Fact]
    public void PartialUpdate_CanToggleProjectNamesAlone()
    {
        var friendship = new Friendship();

        new FriendController.UpdateSharingRequest { ShareProjectNames = false }.ApplyTo(friendship);

        Assert.False(friendship.ShareProjectNames);
        Assert.True(friendship.ShareFocusSessions);
    }
}
