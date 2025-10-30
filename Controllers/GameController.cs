using Microsoft.AspNetCore.Mvc;
using TodoApi.Domain;
using TodoApi.Services;

namespace TodoApi.Controllers;

/// <summary>
/// REST API controller for game room management.
/// Handles room creation and listing. Real-time gameplay happens via SignalR.
/// </summary>
[ApiController]
[Route("api/game")]
public class GameController : ControllerBase
{
    private readonly RoomManager _roomManager;
    private readonly ILogger<GameController> _logger;

    public GameController(RoomManager roomManager, ILogger<GameController> logger)
    {
        _roomManager = roomManager;
        _logger = logger;
    }

    /// <summary>
    /// Creates a new game room
    /// </summary>
    /// <param name="request">Room creation parameters</param>
    /// <returns>Created room summary</returns>
    [HttpPost("rooms")]
    [ProducesResponseType(typeof(RoomSummaryDto), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> CreateRoom([FromBody] CreateRoomRequest request)
    {
        try
        {
            _logger.LogInformation("Creating room: {Name}, Type: {GameType}", request.Name, request.GameType);

            var room = await _roomManager.CreateRoomAsync(request);
            var summary = room.ToSummary();

            return CreatedAtAction(nameof(GetRoom), new { roomId = room.RoomId }, summary);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error creating room");
            return BadRequest(new { error = "Failed to create room", details = ex.Message });
        }
    }

    /// <summary>
    /// Lists all active game rooms
    /// </summary>
    /// <returns>List of room summaries</returns>
    [HttpGet("rooms")]
    [ProducesResponseType(typeof(List<RoomSummaryDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> ListRooms()
    {
        try
        {
            var rooms = await _roomManager.ListRoomsAsync();
            var summaries = rooms.Select(r => r.ToSummary()).ToList();

            return Ok(summaries);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error listing rooms");
            return StatusCode(500, new { error = "Failed to list rooms", details = ex.Message });
        }
    }

    /// <summary>
    /// Gets details of a specific room
    /// </summary>
    /// <param name="roomId">Room identifier</param>
    /// <returns>Room summary</returns>
    [HttpGet("rooms/{roomId}")]
    [ProducesResponseType(typeof(RoomSummaryDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetRoom(string roomId)
    {
        try
        {
            var room = await _roomManager.GetRoomAsync(roomId);

            if (room == null)
                return NotFound(new { error = "Room not found" });

            return Ok(room.ToSummary());
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error getting room {RoomId}", roomId);
            return StatusCode(500, new { error = "Failed to get room", details = ex.Message });
        }
    }

    /// <summary>
    /// Health check endpoint for the game system
    /// </summary>
    [HttpGet("health")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public IActionResult HealthCheck()
    {
        return Ok(new
        {
            status = "healthy",
            service = "game-api",
            timestamp = DateTime.UtcNow,
            features = new[] { "chess", "signalr", "rest-api" }
        });
    }
}
