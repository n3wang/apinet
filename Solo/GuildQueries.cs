using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using TodoApi.Data;
using TodoApi.Models;

namespace TodoApi.Solo;

/// Shared DB loading for a guild's members/snapshots/posts, so both the
/// authenticated (`GuildController`) and anonymous (`PublicGuildController`)
/// endpoints assemble the same inputs for [GuildViewBuilder].
public static class GuildQueries
{
    public static async Task<(
        List<GuildMembership> Memberships,
        Dictionary<string, JsonObject?> Payloads,
        List<GuildPost> Posts)> LoadAsync(TodoContext db, Guid guildId, CancellationToken ct)
    {
        var memberships = await db.GuildMemberships.Where(m => m.GuildId == guildId).ToListAsync(ct);
        var userIds = memberships.Select(m => m.UserId).ToList();
        var snapshots = await db.SoloSnapshots
            .Where(s => userIds.Contains(s.UserId) && s.HasData)
            .ToListAsync(ct);
        var payloads = snapshots.ToDictionary(
            s => s.UserId,
            s => JsonNode.Parse(s.Payload.RootElement.GetRawText()) as JsonObject);
        var posts = await db.GuildPosts
            .Where(p => p.GuildId == guildId)
            .OrderByDescending(p => p.CreatedAt)
            .Take(50)
            .ToListAsync(ct);

        return (memberships, payloads, posts);
    }
}
