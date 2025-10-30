namespace TodoApi.Models;

/// <summary>
/// Represents the type of board game
/// </summary>
public enum GameType
{
    Chess = 0,
    Checkers = 1,
    // Future games can be added here (Catan, Go, etc.)
}

/// <summary>
/// Represents a game room where players can join and play
/// </summary>
public class GameRoom
{
    public int Id { get; set; }

    /// <summary>
    /// Unique identifier for SignalR groups and client reference
    /// </summary>
    public string RoomId { get; set; } = Guid.NewGuid().ToString("N");

    public string Name { get; set; } = "Game Room";

    public GameType GameType { get; set; }

    public int MaxPlayers { get; set; } = 2;

    /// <summary>
    /// Flexible game-specific options stored as JSON (e.g., time controls for chess)
    /// </summary>
    public string OptionsJson { get; set; } = "{}";

    /// <summary>
    /// Room status: lobby, active, finished
    /// </summary>
    public string Status { get; set; } = "lobby";

    /// <summary>
    /// Which rules variant to use (e.g., "chess:standard", "chess:960")
    /// </summary>
    public string? RulesKey { get; set; }

    /// <summary>
    /// Current game state stored as JSON (managed by IGameRules implementations)
    /// </summary>
    public string? StateJson { get; set; }

    /// <summary>
    /// Monotonic event sequence number for optimistic concurrency
    /// </summary>
    public int Sequence { get; set; } = 0;

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public DateTime? StartedAt { get; set; }

    public DateTime? FinishedAt { get; set; }

    // Navigation properties
    public List<PlayerSeat> Seats { get; set; } = new();
    public List<GameMove> Moves { get; set; } = new();
}
