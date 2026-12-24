namespace TodoApi.Models;

/// One direction of a mutual friendship: [UserId] befriended
/// [FriendUserId] and holds *their own* outbound sharing prefs toward that
/// friend. A friendship is always stored as two rows (A→B, B→A), created and
/// deleted together, so each side controls what the other sees.
public class Friendship
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string UserId { get; set; } = string.Empty;
    public string FriendUserId { get; set; } = string.Empty;

    public bool ShareFocusSessions { get; set; } = true;
    public bool ShareWorkoutSessions { get; set; } = true;

    /// Journal entries the owner published with "Friends" visibility.
    public bool ShareJournal { get; set; } = true;

    /// When false, my focus sessions still show to this friend but without
    /// the project name.
    public bool ShareProjectNames { get; set; } = true;

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}
