using Google.Apis.Auth;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using TodoApi.Auth;

namespace TodoApi.Controllers;

[ApiController]
[Route("api/auth")]
public class AuthController : ControllerBase
{
    private readonly UserManager<IdentityUser> _users;
    private readonly JwtTokenService _tokens;
    private readonly IConfiguration _config;
    private readonly ILogger<AuthController> _logger;

    public AuthController(
        UserManager<IdentityUser> users,
        JwtTokenService tokens,
        IConfiguration config,
        ILogger<AuthController> logger)
    {
        _users = users;
        _tokens = tokens;
        _config = config;
        _logger = logger;
    }

    [HttpPost("register")]
    public async Task<ActionResult<AuthResponse>> Register([FromBody] RegisterRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Email) || string.IsNullOrWhiteSpace(request.Password))
        {
            return BadRequest(new { error = "email and password are required" });
        }

        var user = new IdentityUser
        {
            UserName = request.Email.Trim(),
            Email = request.Email.Trim(),
        };
        var created = await _users.CreateAsync(user, request.Password);
        if (!created.Succeeded)
        {
            return BadRequest(new { errors = created.Errors.Select(e => e.Description) });
        }

        return Ok(await _tokens.IssueAsync(user, ct));
    }

    [HttpPost("login")]
    public async Task<ActionResult<AuthResponse>> Login([FromBody] LoginRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Email) || string.IsNullOrWhiteSpace(request.Password))
        {
            return BadRequest(new { error = "email and password are required" });
        }

        var user = await _users.FindByEmailAsync(request.Email.Trim());
        if (user == null || !await _users.CheckPasswordAsync(user, request.Password))
        {
            return Unauthorized(new { error = "invalid credentials" });
        }

        return Ok(await _tokens.IssueAsync(user, ct));
    }

    [HttpPost("google")]
    public async Task<ActionResult<AuthResponse>> Google([FromBody] GoogleLoginRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.IdToken))
        {
            return BadRequest(new { error = "idToken is required" });
        }

        GoogleJsonWebSignature.Payload payload;
        try
        {
            var settings = new GoogleJsonWebSignature.ValidationSettings();
            var clientIds = _config.GetSection("Google:ClientIds").Get<string[]>() ?? [];
            if (clientIds.Length > 0)
            {
                settings.Audience = clientIds;
            }

            payload = await GoogleJsonWebSignature.ValidateAsync(request.IdToken, settings);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Google token validation failed");
            return Unauthorized(new { error = "invalid google token" });
        }

        var email = payload.Email;
        if (string.IsNullOrWhiteSpace(email))
        {
            return Unauthorized(new { error = "google account has no email" });
        }

        var user = await _users.FindByEmailAsync(email);
        if (user == null)
        {
            user = new IdentityUser
            {
                UserName = email,
                Email = email,
                EmailConfirmed = payload.EmailVerified,
            };
            var created = await _users.CreateAsync(user);
            if (!created.Succeeded)
            {
                return BadRequest(new { errors = created.Errors.Select(e => e.Description) });
            }
        }

        var login = await _users.FindByLoginAsync("Google", payload.Subject);
        if (login == null)
        {
            await _users.AddLoginAsync(user, new UserLoginInfo("Google", payload.Subject, "Google"));
        }

        return Ok(await _tokens.IssueAsync(user, ct));
    }

    [HttpPost("refresh")]
    public async Task<ActionResult<AuthResponse>> Refresh([FromBody] RefreshRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.RefreshToken))
        {
            return BadRequest(new { error = "refreshToken is required" });
        }

        var stored = await _tokens.FindValidAsync(request.RefreshToken, ct);
        if (stored == null)
        {
            return Unauthorized(new { error = "invalid refresh token" });
        }

        var user = await _users.FindByIdAsync(stored.UserId);
        if (user == null)
        {
            return Unauthorized(new { error = "user not found" });
        }

        await _tokens.RevokeAsync(stored, ct);
        return Ok(await _tokens.IssueAsync(user, ct));
    }

    [HttpPost("logout")]
    public async Task<IActionResult> Logout([FromBody] LogoutRequest? request, CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(request?.RefreshToken))
        {
            var stored = await _tokens.FindValidAsync(request.RefreshToken, ct);
            if (stored != null)
            {
                await _tokens.RevokeAsync(stored, ct);
            }
        }

        return NoContent();
    }
}
