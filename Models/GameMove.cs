namespace TodoApi.Models;

/// <summary>
/// Represents a single move in a game (for history and replay)
/// </summary>
public class GameMove
{
    public int Id { get; set; }

    public int GameRoomId { get; set; }

    /// <summary>
    /// User who made the move
    /// </summary>
    public string UserId { get; set; } = default!;

    /// <summary>
    /// Sequence number of this move in the game
    /// </summary>
    public int MoveNumber { get; set; }

    /// <summary>
    /// Move data stored as JSON (format depends on game type)
    /// Example for chess: {"from":"e2","to":"e4","piece":"pawn"}
    /// </summary>
    public string MoveJson { get; set; } = default!;

    /// <summary>
    /// Optional idempotency key to prevent duplicate moves
    /// </summary>
    public string? IdempotencyKey { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    // Navigation property
    public GameRoom GameRoom { get; set; } = default!;
}
