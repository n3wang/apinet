using Microsoft.AspNetCore.Identity;
using TodoApi.Data;

namespace TodoApi.Solo;

/// Public-facing name for a user: their public profile display name, else
/// the local part of their email, else "Member". Shared by guilds + friends.
public static class DisplayNames
{
    public static async Task<string> ResolveAsync(
        TodoContext db,
        UserManager<IdentityUser> users,
        string userId,
        CancellationToken ct)
    {
        var profile = await db.PublicProfiles.FindAsync([userId], ct);
        if (!string.IsNullOrWhiteSpace(profile?.DisplayName))
        {
            return profile!.DisplayName;
        }

        var user = await users.FindByIdAsync(userId);
        var email = user?.Email;
        if (!string.IsNullOrWhiteSpace(email))
        {
            var at = email.IndexOf('@');
            return at > 0 ? email[..at] : email;
        }

        return "Member";
    }
}
