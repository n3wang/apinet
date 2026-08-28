namespace TodoApi.Models;

public class GuildMembership
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid GuildId { get; set; }
    public string UserId { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;

    public bool ShareAllProjects { get; set; } = true;
    public List<string> SharedProjectNames { get; set; } = [];
    public bool ShareFocusSessions { get; set; } = true;
    public bool ShareWorkoutSessions { get; set; } = true;

    public DateTime JoinedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}
