using Microsoft.AspNetCore.SignalR;
using TodoApi.Domain;
using TodoApi.Services;

namespace TodoApi.Hubs;

/// <summary>
/// SignalR hub for real-time game communication.
/// Clients connect via WebSocket and join rooms to play games.
/// </summary>
public class GameHub : Hub
{
    private readonly RoomManager _roomManager;
    private readonly ILogger<GameHub> _logger;

    public GameHub(RoomManager roomManager, ILogger<GameHub> logger)
    {
        _roomManager = roomManager;
        _logger = logger;
    }

    /// <summary>
    /// Client joins a game room
    /// </summary>
    public async Task JoinRoom(JoinRoomRequest request)
    {
        try
        {
            var (success, error, room) = await _roomManager.TryJoinAsync(request);

            if (!success)
            {
                await Clients.Caller.SendAsync("error", new { code = error ?? "JOIN_FAILED" });
                return;
            }

            // Add this connection to the SignalR group for the room
            await Groups.AddToGroupAsync(Context.ConnectionId, request.RoomId);

            _logger.LogInformation("Player {UserId} joined room {RoomId}", request.UserId, request.RoomId);

            // Notify all players in the room about the new player
            await Clients.Group(request.RoomId).SendAsync("event", new GameEventDto(
                request.RoomId,
                room!.Sequence + 1,
                "player_joined",
                new
                {
                    userId = request.UserId,
                    displayName = request.DisplayName,
                    playerCount = room.Seats.Count,
                    maxPlayers = room.MaxPlayers
                }
            ));

            // Send current state to the joining player if game is active
            if (room.Status == "active" && room.StateJson != null)
            {
                // Get the rules to render the state
                var state = System.Text.Json.JsonSerializer.Deserialize<object>(room.StateJson)!;
                await Clients.Caller.SendAsync("match_state", new MatchStateDto(
                    room.RoomId,
                    room.Sequence,
                    state,
                    room.Status
                ));
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error joining room");
            await Clients.Caller.SendAsync("error", new { code = "INTERNAL_ERROR", message = ex.Message });
        }
    }

    /// <summary>
    /// Starts a game (transitions from lobby to active state)
    /// </summary>
    public async Task StartGame(string roomId)
    {
        try
        {
            var (success, error, initialState) = await _roomManager.StartGameAsync(roomId);

            if (!success)
            {
                await Clients.Caller.SendAsync("error", new { code = error ?? "START_FAILED" });
                return;
            }

            var room = await _roomManager.GetRoomAsync(roomId);
            if (room == null)
            {
                await Clients.Caller.SendAsync("error", new { code = "ROOM_NOT_FOUND" });
                return;
            }

            _logger.LogInformation("Game started in room {RoomId}", roomId);

            // Notify all players that the game has started
            await Clients.Group(roomId).SendAsync("event", new GameEventDto(
                roomId,
                room.Sequence,
                "game_started",
                new { startedAt = room.StartedAt }
            ));

            // Send initial game state to all players
            await Clients.Group(roomId).SendAsync("match_state", new MatchStateDto(
                roomId,
                room.Sequence,
                initialState!,
                room.Status
            ));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error starting game");
            await Clients.Caller.SendAsync("error", new { code = "INTERNAL_ERROR", message = ex.Message });
        }
    }

    /// <summary>
    /// Submits a move in the game
    /// </summary>
    public async Task PlayMove(string roomId, string playerId, MoveEnvelope move)
    {
        try
        {
            var (success, error, evt, state) = await _roomManager.PlayMoveAsync(
                roomId,
                playerId,
                move.IdempotencyKey,
                move.Move
            );

            if (!success)
            {
                await Clients.Caller.SendAsync("error", new { code = error ?? "MOVE_FAILED" });
                return;
            }

            _logger.LogInformation("Move played in room {RoomId} by {PlayerId}", roomId, playerId);

            // Broadcast move event to all players in the room
            await Clients.Group(roomId).SendAsync("event", evt!);

            // Broadcast updated game state to all players
            await Clients.Group(roomId).SendAsync("match_state", state!);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error playing move");
            await Clients.Caller.SendAsync("error", new { code = "INTERNAL_ERROR", message = ex.Message });
        }
    }

    /// <summary>
    /// Sends a command (resign, draw offer, chat, etc.)
    /// </summary>
    public async Task SendCommand(string roomId, string playerId, CommandEnvelope command)
    {
        try
        {
            var (success, error, evt, state) = await _roomManager.SendCommandAsync(roomId, playerId, command);

            if (!success)
            {
                await Clients.Caller.SendAsync("error", new { code = error ?? "COMMAND_FAILED" });
                return;
            }

            _logger.LogInformation("Command {CommandType} sent in room {RoomId} by {PlayerId}",
                command.Type, roomId, playerId);

            // Broadcast command event to all players
            await Clients.Group(roomId).SendAsync("event", evt!);

            // Broadcast updated state if command changed it
            await Clients.Group(roomId).SendAsync("match_state", state!);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error sending command");
            await Clients.Caller.SendAsync("error", new { code = "INTERNAL_ERROR", message = ex.Message });
        }
    }

    /// <summary>
    /// Called when a client disconnects
    /// </summary>
    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        if (exception != null)
        {
            _logger.LogWarning(exception, "Client disconnected with error: {ConnectionId}", Context.ConnectionId);
        }
        else
        {
            _logger.LogInformation("Client disconnected: {ConnectionId}", Context.ConnectionId);
        }

        await base.OnDisconnectedAsync(exception);
    }
}
