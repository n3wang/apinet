using System.Text.Json;
using TodoApi.Models;

namespace TodoApi.Domain;

/// <summary>
/// Minimalistic chess rules implementation.
/// Uses a simplified state model with basic validation.
/// </summary>
public class ChessRules : IGameRules
{
    public string Key => "chess:standard";

    // Internal state representation
    private record ChessState(
        string Turn,           // "white" or "black"
        string Position,       // Simplified position string (could be FEN in full implementation)
        long WhiteTimeMs,      // Remaining time for white in milliseconds
        long BlackTimeMs,      // Remaining time for black in milliseconds
        int MoveCount,         // Number of moves made
        string? Winner,        // Winner color if game is finished
        string? GameOverReason // Reason game ended (checkmate, timeout, resign, etc.)
    );

    public (bool ok, string? error, object? initialState) CreateInitialState(GameRoom room)
    {
        // Parse time control from options
        var options = JsonSerializer.Deserialize<Dictionary<string, object>>(room.OptionsJson)
                      ?? new Dictionary<string, object>();

        long baseTimeMs = GetTimeMs(options, "baseMin", 5 * 60 * 1000); // Default 5 minutes
        long incrementMs = GetTimeMs(options, "incSec", 3 * 1000);      // Default 3 seconds

        // Store increment in options for later use
        options["incMs"] = incrementMs;
        room.OptionsJson = JsonSerializer.Serialize(options);

        // Assign colors to players
        if (room.Seats.Count >= 1)
        {
            var tags1 = JsonSerializer.Deserialize<Dictionary<string, string>>(room.Seats[0].TagsJson)
                        ?? new Dictionary<string, string>();
            tags1["color"] = "white";
            room.Seats[0].TagsJson = JsonSerializer.Serialize(tags1);
        }

        if (room.Seats.Count >= 2)
        {
            var tags2 = JsonSerializer.Deserialize<Dictionary<string, string>>(room.Seats[1].TagsJson)
                        ?? new Dictionary<string, string>();
            tags2["color"] = "black";
            room.Seats[1].TagsJson = JsonSerializer.Serialize(tags2);
        }

        var state = new ChessState(
            Turn: "white",
            Position: "rnbqkbnr/pppppppp/8/8/8/8/PPPPPPPP/RNBQKBNR", // Starting position (simplified FEN)
            WhiteTimeMs: baseTimeMs,
            BlackTimeMs: baseTimeMs,
            MoveCount: 0,
            Winner: null,
            GameOverReason: null
        );

        return (true, null, state);
    }

    public (bool ok, string? error) ValidateMove(GameRoom room, object stateObj, string playerId, Dictionary<string, object> moveData)
    {
        if (stateObj is not ChessState state)
            return (false, "INVALID_STATE_TYPE");

        // Check if game is already over
        if (state.Winner != null)
            return (false, "GAME_ALREADY_FINISHED");

        // Find the player's seat
        var seat = room.Seats.FirstOrDefault(s => s.UserId == playerId);
        if (seat == null)
            return (false, "PLAYER_NOT_IN_ROOM");

        // Get player's color
        var tags = JsonSerializer.Deserialize<Dictionary<string, string>>(seat.TagsJson)
                   ?? new Dictionary<string, string>();
        if (!tags.TryGetValue("color", out var playerColor))
            return (false, "PLAYER_HAS_NO_COLOR");

        // Check if it's this player's turn
        if (state.Turn != playerColor)
            return (false, "NOT_YOUR_TURN");

        // Validate move format
        if (!moveData.ContainsKey("from") || !moveData.ContainsKey("to"))
            return (false, "INVALID_MOVE_FORMAT");

        var from = moveData["from"]?.ToString();
        var to = moveData["to"]?.ToString();

        if (string.IsNullOrEmpty(from) || string.IsNullOrEmpty(to))
            return (false, "INVALID_MOVE_FORMAT");

        // Basic square validation (should be like "e2", "e4")
        if (!IsValidSquare(from) || !IsValidSquare(to))
            return (false, "INVALID_SQUARE");

        // In a real implementation, validate:
        // - Piece exists at 'from' square
        // - Piece belongs to current player
        // - Move is legal for that piece type
        // - Move doesn't leave king in check
        // - etc.

        return (true, null);
    }

    public object ApplyMove(GameRoom room, object stateObj, string playerId, Dictionary<string, object> moveData, long serverMs)
    {
        var state = (ChessState)stateObj;

        // Get time increment from room options
        var options = JsonSerializer.Deserialize<Dictionary<string, object>>(room.OptionsJson)
                      ?? new Dictionary<string, object>();
        long incrementMs = GetTimeMs(options, "incMs", 0);

        // Update position (simplified - just store the move)
        var from = moveData["from"]!.ToString();
        var to = moveData["to"]!.ToString();
        var newPosition = $"{state.Position}|{from}{to}"; // Simplified move history

        // Update time and switch turn
        string newTurn;
        long newWhiteTime = state.WhiteTimeMs;
        long newBlackTime = state.BlackTimeMs;

        if (state.Turn == "white")
        {
            // Subtract time elapsed (simplified: subtract 1 second per move)
            newWhiteTime = Math.Max(0, state.WhiteTimeMs - 1000) + incrementMs;
            newTurn = "black";
        }
        else
        {
            newBlackTime = Math.Max(0, state.BlackTimeMs - 1000) + incrementMs;
            newTurn = "white";
        }

        // Check for timeout
        string? winner = null;
        string? gameOverReason = null;

        if (newWhiteTime <= 0)
        {
            winner = "black";
            gameOverReason = "timeout";
            room.Status = "finished";
            room.FinishedAt = DateTime.UtcNow;
        }
        else if (newBlackTime <= 0)
        {
            winner = "white";
            gameOverReason = "timeout";
            room.Status = "finished";
            room.FinishedAt = DateTime.UtcNow;
        }

        return new ChessState(
            Turn: newTurn,
            Position: newPosition,
            WhiteTimeMs: newWhiteTime,
            BlackTimeMs: newBlackTime,
            MoveCount: state.MoveCount + 1,
            Winner: winner,
            GameOverReason: gameOverReason
        );
    }

    public (bool handled, string? error, object? resultingState, GameEventDto? sideEvent) HandleCommand(
        GameRoom room, object stateObj, string playerId, CommandEnvelope command, long serverMs)
    {
        var state = (ChessState)stateObj;

        switch (command.Type.ToLower())
        {
            case "resign":
                {
                    // Find who resigned
                    var seat = room.Seats.FirstOrDefault(s => s.UserId == playerId);
                    if (seat == null)
                        return (false, "PLAYER_NOT_IN_ROOM", null, null);

                    var tags = JsonSerializer.Deserialize<Dictionary<string, string>>(seat.TagsJson)
                               ?? new Dictionary<string, string>();
                    var resignerColor = tags.GetValueOrDefault("color", "");

                    // Winner is the opponent
                    var winner = resignerColor == "white" ? "black" : "white";

                    var newState = state with
                    {
                        Winner = winner,
                        GameOverReason = "resign"
                    };

                    room.Status = "finished";
                    room.FinishedAt = DateTime.UtcNow;

                    var evt = new GameEventDto(
                        room.RoomId,
                        room.Sequence + 1,
                        "game_over",
                        new { winner, reason = "resign", resignedBy = playerId }
                    );

                    return (true, null, newState, evt);
                }

            case "offer_draw":
                {
                    var evt = new GameEventDto(
                        room.RoomId,
                        room.Sequence + 1,
                        "draw_offered",
                        new { offeredBy = playerId }
                    );
                    return (true, null, state, evt);
                }

            case "accept_draw":
                {
                    var newState = state with
                    {
                        Winner = "draw",
                        GameOverReason = "agreement"
                    };

                    room.Status = "finished";
                    room.FinishedAt = DateTime.UtcNow;

                    var evt = new GameEventDto(
                        room.RoomId,
                        room.Sequence + 1,
                        "game_over",
                        new { winner = "draw", reason = "agreement" }
                    );

                    return (true, null, newState, evt);
                }

            default:
                return (false, $"UNKNOWN_COMMAND: {command.Type}", null, null);
        }
    }

    public object Render(object stateObj)
    {
        // Return the state as-is (it's already simple)
        // In a real implementation, might hide opponent's time or other info
        return stateObj;
    }

    // Helper methods
    private static bool IsValidSquare(string square)
    {
        if (square.Length != 2)
            return false;

        char file = square[0];
        char rank = square[1];

        return file >= 'a' && file <= 'h' && rank >= '1' && rank <= '8';
    }

    private static long GetTimeMs(Dictionary<string, object> options, string key, long defaultValue)
    {
        if (!options.TryGetValue(key, out var value))
            return defaultValue;

        // Handle different JSON types
        if (value is JsonElement elem)
        {
            if (elem.ValueKind == JsonValueKind.Number)
            {
                if (elem.TryGetInt64(out var num))
                    return num;
                if (elem.TryGetInt32(out var num32))
                    return num32;
            }
        }

        if (long.TryParse(value?.ToString(), out var parsed))
            return parsed;

        return defaultValue;
    }
}
