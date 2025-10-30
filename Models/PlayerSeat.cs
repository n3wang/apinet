namespace TodoApi.Models;

/// <summary>
/// Represents a player's seat in a game room
/// </summary>
public class PlayerSeat
{
    public int Id { get; set; }

    public int GameRoomId { get; set; }

    /// <summary>
    /// User identifier (can be a username, UUID, or auth user ID)
    /// </summary>
    public string UserId { get; set; } = default!;

    public string DisplayName { get; set; } = default!;

    /// <summary>
    /// Seat index/position (0-based)
    /// </summary>
    public int SeatIndex { get; set; }

    /// <summary>
    /// Game-specific tags stored as JSON (e.g., {"color":"white"} for chess)
    /// </summary>
    public string TagsJson { get; set; } = "{}";

    public DateTime JoinedAt { get; set; } = DateTime.UtcNow;

    // Navigation property
    public GameRoom GameRoom { get; set; } = default!;
}
