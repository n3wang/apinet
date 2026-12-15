namespace TodoApi.Models;

/// A user's personal friend-invite code (shared as `/f/{Code}` or a QR).
/// One per user; regenerating replaces it, which invalidates the old link.
public class FriendCode
{
    public string UserId { get; set; } = string.Empty;
    public string Code { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
