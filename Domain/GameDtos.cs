using TodoApi.Models;

namespace TodoApi.Domain;

// ===== Request DTOs =====

/// <summary>
/// Request to create a new game room
/// </summary>
public record CreateRoomRequest(
    GameType GameType,
    string Name,
    int MaxPlayers,
    Dictionary<string, object>? Options
);

/// <summary>
/// Request to join a game room
/// </summary>
public record JoinRoomRequest(
    string RoomId,
    string UserId,
    string DisplayName
);

/// <summary>
/// Move envelope for submitting a move
/// </summary>
public record MoveEnvelope(
    string IdempotencyKey,
    Dictionary<string, object> Move
);

/// <summary>
/// Generic command envelope (chat, resign, draw offer, etc.)
/// </summary>
public record CommandEnvelope(
    string Type,
    Dictionary<string, object>? Payload
);

// ===== Response DTOs =====

/// <summary>
/// Public summary of a room (for lobby listings)
/// </summary>
public record RoomSummaryDto(
    string RoomId,
    string Name,
    GameType GameType,
    int MaxPlayers,
    int CurrentPlayers,
    Dictionary<string, object> Options,
    string Status
);

/// <summary>
/// Full match state sent to clients
/// </summary>
public record MatchStateDto(
    string RoomId,
    int Sequence,
    object State,
    string Status
);

/// <summary>
/// Event notification sent to clients
/// </summary>
public record GameEventDto(
    string RoomId,
    int Sequence,
    string EventType,
    object Payload
);

// ===== Extension Methods =====

public static class GameRoomExtensions
{
    /// <summary>
    /// Converts a GameRoom entity to a public summary DTO
    /// </summary>
    public static RoomSummaryDto ToSummary(this GameRoom room)
    {
        var options = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, object>>(room.OptionsJson)
                      ?? new Dictionary<string, object>();

        return new RoomSummaryDto(
            room.RoomId,
            room.Name,
            room.GameType,
            room.MaxPlayers,
            room.Seats.Count,
            options,
            room.Status
        );
    }
}
