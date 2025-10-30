using TodoApi.Models;

namespace TodoApi.Domain;

/// <summary>
/// Interface for pluggable game rule implementations.
/// Each game type (Chess, Checkers, etc.) implements this to define its logic.
/// </summary>
public interface IGameRules
{
    /// <summary>
    /// Unique key identifying this rule set (e.g., "chess:standard", "chess:960")
    /// </summary>
    string Key { get; }

    /// <summary>
    /// Creates the initial game state based on room configuration and seated players.
    /// Called when a game starts.
    /// </summary>
    /// <param name="room">The game room with options and players</param>
    /// <returns>Success status, error message if failed, and initial state object</returns>
    (bool ok, string? error, object? initialState) CreateInitialState(GameRoom room);

    /// <summary>
    /// Validates whether a move is legal in the current game state.
    /// Does not modify state - just checks validity.
    /// </summary>
    /// <param name="room">The game room</param>
    /// <param name="state">Current game state</param>
    /// <param name="playerId">User ID of the player making the move</param>
    /// <param name="moveData">Move data (format depends on game type)</param>
    /// <returns>Success status and error message if invalid</returns>
    (bool ok, string? error) ValidateMove(GameRoom room, object state, string playerId, Dictionary<string, object> moveData);

    /// <summary>
    /// Applies a validated move to the game state and returns the new state.
    /// May also update room.Status to "finished" if game ends.
    /// </summary>
    /// <param name="room">The game room (may be modified)</param>
    /// <param name="state">Current game state</param>
    /// <param name="playerId">User ID of the player making the move</param>
    /// <param name="moveData">Move data</param>
    /// <param name="serverMs">Server timestamp in milliseconds</param>
    /// <returns>New game state</returns>
    object ApplyMove(GameRoom room, object state, string playerId, Dictionary<string, object> moveData, long serverMs);

    /// <summary>
    /// Handles generic commands like chat, resign, offer draw, etc.
    /// </summary>
    /// <param name="room">The game room</param>
    /// <param name="state">Current game state</param>
    /// <param name="playerId">User ID sending the command</param>
    /// <param name="command">Command envelope with type and payload</param>
    /// <param name="serverMs">Server timestamp</param>
    /// <returns>Whether handled, error if any, resulting state if changed, and optional side event</returns>
    (bool handled, string? error, object? resultingState, GameEventDto? sideEvent) HandleCommand(
        GameRoom room, object state, string playerId, CommandEnvelope command, long serverMs);

    /// <summary>
    /// Renders the game state into a compact format for clients.
    /// Can hide information if needed (e.g., opponent's hidden cards).
    /// </summary>
    /// <param name="state">Current game state</param>
    /// <returns>Rendered state for client consumption</returns>
    object Render(object state);
}
