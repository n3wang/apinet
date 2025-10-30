using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using TodoApi.Data;
using TodoApi.Domain;
using TodoApi.Models;

namespace TodoApi.Services;

/// <summary>
/// Service for managing game rooms with database persistence.
/// Handles room creation, player joining, game start, moves, and commands.
/// </summary>
public class RoomManager
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly Dictionary<string, IGameRules> _rulesRegistry;

    public RoomManager(IServiceScopeFactory scopeFactory)
    {
        _scopeFactory = scopeFactory;

        // Register game rules implementations
        _rulesRegistry = new Dictionary<string, IGameRules>
        {
            { "chess:standard", new ChessRules() },
            // Add more game types here: { "checkers:standard", new CheckersRules() }
        };
    }

    /// <summary>
    /// Creates a new game room
    /// </summary>
    public async Task<GameRoom> CreateRoomAsync(CreateRoomRequest request)
    {
        using var scope = _scopeFactory.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<TodoContext>();

        var optionsJson = request.Options != null
            ? JsonSerializer.Serialize(request.Options)
            : "{}";

        var room = new GameRoom
        {
            Name = request.Name,
            GameType = request.GameType,
            MaxPlayers = request.MaxPlayers,
            OptionsJson = optionsJson,
            RulesKey = GetDefaultRulesKey(request.GameType)
        };

        context.GameRooms.Add(room);
        await context.SaveChangesAsync();

        return room;
    }

    /// <summary>
    /// Gets a room by its RoomId (includes seats and moves)
    /// </summary>
    public async Task<GameRoom?> GetRoomAsync(string roomId)
    {
        using var scope = _scopeFactory.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<TodoContext>();

        return await context.GameRooms
            .Include(r => r.Seats)
            .Include(r => r.Moves)
            .FirstOrDefaultAsync(r => r.RoomId == roomId);
    }

    /// <summary>
    /// Lists all active rooms
    /// </summary>
    public async Task<List<GameRoom>> ListRoomsAsync()
    {
        using var scope = _scopeFactory.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<TodoContext>();

        return await context.GameRooms
            .Include(r => r.Seats)
            .Where(r => r.Status == "lobby" || r.Status == "active")
            .OrderByDescending(r => r.CreatedAt)
            .ToListAsync();
    }

    /// <summary>
    /// Attempts to join a room
    /// </summary>
    public async Task<(bool success, string? error, GameRoom? room)> TryJoinAsync(JoinRoomRequest request)
    {
        using var scope = _scopeFactory.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<TodoContext>();

        var room = await context.GameRooms
            .Include(r => r.Seats)
            .FirstOrDefaultAsync(r => r.RoomId == request.RoomId);

        if (room == null)
            return (false, "ROOM_NOT_FOUND", null);

        // Check if already joined
        if (room.Seats.Any(s => s.UserId == request.UserId))
            return (true, null, room); // Already in, success

        // Check if room is full
        if (room.Seats.Count >= room.MaxPlayers)
            return (false, "ROOM_FULL", null);

        // Check if game already started (optional - depends on your rules)
        if (room.Status != "lobby")
            return (false, "GAME_ALREADY_STARTED", null);

        // Add player to room
        var seat = new PlayerSeat
        {
            GameRoomId = room.Id,
            UserId = request.UserId,
            DisplayName = request.DisplayName,
            SeatIndex = room.Seats.Count
        };

        context.PlayerSeats.Add(seat);
        await context.SaveChangesAsync();

        // Reload room with updated seats
        room = await GetRoomAsync(request.RoomId);

        return (true, null, room);
    }

    /// <summary>
    /// Starts a game (transitions from lobby to active)
    /// </summary>
    public async Task<(bool success, string? error, object? initialState)> StartGameAsync(string roomId)
    {
        using var scope = _scopeFactory.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<TodoContext>();

        var room = await context.GameRooms
            .Include(r => r.Seats)
            .FirstOrDefaultAsync(r => r.RoomId == roomId);

        if (room == null)
            return (false, "ROOM_NOT_FOUND", null);

        if (room.Status != "lobby")
            return (false, "GAME_ALREADY_STARTED", null);

        if (room.RulesKey == null || !_rulesRegistry.TryGetValue(room.RulesKey, out var rules))
            return (false, "RULES_NOT_FOUND", null);

        // Create initial state using rules
        var (ok, error, initialState) = rules.CreateInitialState(room);
        if (!ok)
            return (false, error, null);

        // Save state and update room
        room.StateJson = JsonSerializer.Serialize(initialState);
        room.Status = "active";
        room.StartedAt = DateTime.UtcNow;
        room.Sequence++;

        await context.SaveChangesAsync();

        return (true, null, rules.Render(initialState!));
    }

    /// <summary>
    /// Processes a move
    /// </summary>
    public async Task<(bool success, string? error, GameEventDto? evt, MatchStateDto? state)> PlayMoveAsync(
        string roomId, string playerId, string idempotencyKey, Dictionary<string, object> moveData)
    {
        using var scope = _scopeFactory.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<TodoContext>();

        var room = await context.GameRooms
            .Include(r => r.Seats)
            .Include(r => r.Moves)
            .FirstOrDefaultAsync(r => r.RoomId == roomId);

        if (room == null)
            return (false, "ROOM_NOT_FOUND", null, null);

        if (room.Status != "active")
            return (false, "GAME_NOT_ACTIVE", null, null);

        if (room.RulesKey == null || !_rulesRegistry.TryGetValue(room.RulesKey, out var rules))
            return (false, "RULES_NOT_FOUND", null, null);

        if (room.StateJson == null)
            return (false, "NO_STATE", null, null);

        // Check idempotency
        if (!string.IsNullOrEmpty(idempotencyKey))
        {
            var existingMove = room.Moves.FirstOrDefault(m => m.IdempotencyKey == idempotencyKey);
            if (existingMove != null)
            {
                // Already processed, return current state
                var currentState = JsonSerializer.Deserialize<object>(room.StateJson)!;
                return (true, null,
                    new GameEventDto(room.RoomId, room.Sequence, "move", moveData),
                    new MatchStateDto(room.RoomId, room.Sequence, rules.Render(currentState), room.Status));
            }
        }

        // Deserialize state
        var state = JsonSerializer.Deserialize<object>(room.StateJson)!;

        // Validate move
        var validation = rules.ValidateMove(room, state, playerId, moveData);
        if (!validation.ok)
            return (false, validation.error, null, null);

        // Apply move
        var serverMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var newState = rules.ApplyMove(room, state, playerId, moveData, serverMs);

        // Save move to database
        var move = new GameMove
        {
            GameRoomId = room.Id,
            UserId = playerId,
            MoveNumber = room.Moves.Count + 1,
            MoveJson = JsonSerializer.Serialize(moveData),
            IdempotencyKey = idempotencyKey
        };

        context.GameMoves.Add(move);

        // Update room state
        room.StateJson = JsonSerializer.Serialize(newState);
        room.Sequence++;

        await context.SaveChangesAsync();

        // Create response DTOs
        var evt = new GameEventDto(room.RoomId, room.Sequence, "move", moveData);
        var stateDto = new MatchStateDto(room.RoomId, room.Sequence, rules.Render(newState), room.Status);

        return (true, null, evt, stateDto);
    }

    /// <summary>
    /// Handles generic commands (resign, draw offer, etc.)
    /// </summary>
    public async Task<(bool success, string? error, GameEventDto? evt, MatchStateDto? state)> SendCommandAsync(
        string roomId, string playerId, CommandEnvelope command)
    {
        using var scope = _scopeFactory.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<TodoContext>();

        var room = await context.GameRooms
            .Include(r => r.Seats)
            .FirstOrDefaultAsync(r => r.RoomId == roomId);

        if (room == null)
            return (false, "ROOM_NOT_FOUND", null, null);

        if (room.RulesKey == null || !_rulesRegistry.TryGetValue(room.RulesKey, out var rules))
            return (false, "RULES_NOT_FOUND", null, null);

        if (room.StateJson == null)
            return (false, "NO_STATE", null, null);

        var state = JsonSerializer.Deserialize<object>(room.StateJson)!;
        var serverMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

        var (handled, error, resultingState, sideEvent) = rules.HandleCommand(room, state, playerId, command, serverMs);

        if (!handled && error != null)
            return (false, error, null, null);

        // Update state if changed
        if (resultingState != null)
        {
            room.StateJson = JsonSerializer.Serialize(resultingState);
            state = resultingState;
        }

        if (sideEvent != null)
        {
            room.Sequence = sideEvent.Sequence;
        }

        room.Sequence++;

        await context.SaveChangesAsync();

        var evt = sideEvent ?? new GameEventDto(room.RoomId, room.Sequence, "command", new { command.Type, command.Payload });
        var stateDto = new MatchStateDto(room.RoomId, room.Sequence, rules.Render(state), room.Status);

        return (true, null, evt, stateDto);
    }

    // Helper methods
    private static string GetDefaultRulesKey(GameType gameType)
    {
        return gameType switch
        {
            GameType.Chess => "chess:standard",
            GameType.Checkers => "checkers:standard",
            _ => "chess:standard"
        };
    }
}
