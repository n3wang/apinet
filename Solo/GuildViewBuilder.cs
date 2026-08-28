using System.Text.Json.Nodes;
using TodoApi.Models;

namespace TodoApi.Solo;

public record GuildRankingEntry(string DisplayName, int TotalMinutes, int TotalSessions, bool IsMe);

public record GuildFeedEntry(
    string Kind, // "activity" | "post"
    string DisplayName,
    string? Date,
    string? Text,
    int? Minutes,
    string? ProjectName,
    string? Type);

/// Combines every member's derived progress ([GuildProgressReader]) with the
/// guild's free-text [GuildPost]s into one ranking + feed — shared by the
/// authenticated guild-detail endpoint and the anonymous public one so both
/// render identically.
public static class GuildViewBuilder
{
    public static (List<GuildRankingEntry> Ranking, List<GuildFeedEntry> Feed) Build(
        IEnumerable<GuildMembership> memberships,
        IReadOnlyDictionary<string, JsonObject?> payloadsByUserId,
        IEnumerable<GuildPost> posts,
        string? currentUserId,
        int feedLimit = 50)
    {
        var ranking = new List<GuildRankingEntry>();
        var feed = new List<GuildFeedEntry>();

        foreach (var member in memberships)
        {
            payloadsByUserId.TryGetValue(member.UserId, out var payload);
            var progress = GuildProgressReader.Read(payload, member);
            ranking.Add(new GuildRankingEntry(
                member.DisplayName,
                progress.TotalMinutes,
                progress.TotalSessions,
                member.UserId == currentUserId));

            foreach (var entry in progress.Entries)
            {
                feed.Add(new GuildFeedEntry(
                    "activity",
                    member.DisplayName,
                    entry.Date,
                    null,
                    entry.Minutes,
                    entry.ProjectName,
                    entry.Type));
            }
        }

        foreach (var post in posts)
        {
            feed.Add(new GuildFeedEntry(
                "post",
                post.DisplayName,
                post.CreatedAt.ToString("o"),
                post.Text,
                null,
                null,
                null));
        }

        ranking = ranking.OrderByDescending(r => r.TotalMinutes).ToList();
        feed = feed.OrderByDescending(f => f.Date, StringComparer.Ordinal).Take(feedLimit).ToList();

        return (ranking, feed);
    }
}
