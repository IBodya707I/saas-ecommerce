using System.Security.Claims;
using Auth.Api.Data;
using Auth.Api.Dtos;
using Auth.Api.Models;
using Auth.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Auth.Api.Controllers;

[ApiController]
[Route("auth")]
public sealed class AuthController : ControllerBase
{
    private const string RefreshTokenCookieName = "refreshToken";

    private readonly UserManager<ApplicationUser> _userManager;
    private readonly SignInManager<ApplicationUser> _signInManager;
    private readonly ApplicationDbContext _db;
    private readonly IJwtTokenService _jwtTokenService;
    private readonly IEmailService _emailService;
    private readonly IHostEnvironment _env;
    private readonly ILogger<AuthController> _logger;

    public AuthController(
        UserManager<ApplicationUser> userManager,
        SignInManager<ApplicationUser> signInManager,
        ApplicationDbContext db,
        IJwtTokenService jwtTokenService,
        IEmailService emailService,
        IHostEnvironment env,
        ILogger<AuthController> logger)
    {
        _userManager = userManager;
        _signInManager = signInManager;
        _db = db;
        _jwtTokenService = jwtTokenService;
        _emailService = emailService;
        _env = env;
        _logger = logger;
    }

    [HttpPost("register")]
    [AllowAnonymous]
    public async Task<ActionResult<RegisterResponse>> Register([FromBody] RegisterRequest request, CancellationToken ct)
    {
        var user = new ApplicationUser
        {
            UserName = request.UserName,
            Email = request.Email,
            FullName = request.FullName,
            EmailConfirmed = false
        };

        var result = await _userManager.CreateAsync(user, request.Password);
        if (!result.Succeeded)
        {
            return BadRequest(new ProblemDetails
            {
                Status = StatusCodes.Status400BadRequest,
                Title = "Registration failed",
                Detail = string.Join("; ", result.Errors.Select(e => e.Description))
            });
        }

        await _userManager.AddToRoleAsync(user, "User");

        var token = await _userManager.GenerateEmailConfirmationTokenAsync(user);
        await _emailService.SendEmailAsync(
            user.Email!,
            "Verify your email",
            $"Email verification token for {user.Id}: {token}",
            ct);

        _logger.LogInformation("Registered new user {UserId} ({Email}); confirmation required", user.Id, user.Email);

        return StatusCode(StatusCodes.Status201Created, new RegisterResponse(
            user.Id,
            user.Email!,
            "Registration successful. Please verify your email before logging in.",
            _env.IsDevelopment() ? token : null));
    }

    [HttpPost("login")]
    [AllowAnonymous]
    public async Task<ActionResult<AuthResponse>> Login([FromBody] LoginRequest request, CancellationToken ct)
    {
        var user = await _userManager.FindByEmailAsync(request.EmailOrUserName)
            ?? await _userManager.FindByNameAsync(request.EmailOrUserName);

        if (user is null)
        {
            return Unauthorized(new ProblemDetails
            {
                Status = StatusCodes.Status401Unauthorized,
                Title = "Authentication failed",
                Detail = "Invalid credentials."
            });
        }

        if (!user.EmailConfirmed)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new ProblemDetails
            {
                Status = StatusCodes.Status403Forbidden,
                Title = "Email not confirmed",
                Detail = "Please verify your email address before signing in."
            });
        }

        var signInResult = await _signInManager.CheckPasswordSignInAsync(user, request.Password, lockoutOnFailure: true);
        if (signInResult.IsNotAllowed)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new ProblemDetails
            {
                Status = StatusCodes.Status403Forbidden,
                Title = "Email not confirmed",
                Detail = "Please verify your email address before signing in."
            });
        }

        if (signInResult.IsLockedOut)
        {
            _logger.LogWarning("Locked out login attempt for user {UserId}", user.Id);
            return StatusCode(StatusCodes.Status423Locked, new ProblemDetails
            {
                Status = StatusCodes.Status423Locked,
                Title = "Account locked",
                Detail = "Too many failed login attempts. Try again later."
            });
        }

        if (!signInResult.Succeeded)
        {
            return Unauthorized(new ProblemDetails
            {
                Status = StatusCodes.Status401Unauthorized,
                Title = "Authentication failed",
                Detail = "Invalid credentials."
            });
        }

        return await IssueTokensAsync(user, ct);
    }

    [HttpPost("verify-email")]
    [AllowAnonymous]
    public async Task<IActionResult> VerifyEmail([FromBody] VerifyEmailRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.UserId) && string.IsNullOrWhiteSpace(request.Email))
        {
            return BadRequest(new ProblemDetails
            {
                Status = StatusCodes.Status400BadRequest,
                Title = "Invalid verification request",
                Detail = "Either UserId or Email must be provided."
            });
        }

        ApplicationUser? user = !string.IsNullOrWhiteSpace(request.UserId)
            ? await _userManager.FindByIdAsync(request.UserId)
            : await _userManager.FindByEmailAsync(request.Email!);

        if (user is null)
        {
            return NotFound(new ProblemDetails
            {
                Status = StatusCodes.Status404NotFound,
                Title = "User not found",
                Detail = "User could not be found."
            });
        }

        var result = await _userManager.ConfirmEmailAsync(user, request.Token);
        if (!result.Succeeded)
        {
            return BadRequest(new ProblemDetails
            {
                Status = StatusCodes.Status400BadRequest,
                Title = "Email verification failed",
                Detail = string.Join("; ", result.Errors.Select(e => e.Description))
            });
        }

        return Ok(new { message = "Email verified successfully." });
    }

    [HttpPost("resend-verification")]
    [AllowAnonymous]
    public async Task<IActionResult> ResendVerification([FromBody] ResendVerificationRequest request, CancellationToken ct)
    {
        var user = await _userManager.FindByEmailAsync(request.Email);
        string? token = null;

        if (user is not null && !user.EmailConfirmed)
        {
            token = await _userManager.GenerateEmailConfirmationTokenAsync(user);
            await _emailService.SendEmailAsync(
                user.Email!,
                "Verify your email",
                $"Email verification token for {user.Id}: {token}",
                ct);
        }

        return Ok(new
        {
            message = "If the email exists and is unconfirmed, a verification email has been sent.",
            verificationToken = (_env.IsDevelopment() && token is not null) ? token : null
        });
    }

    [HttpPost("forgot-password")]
    [AllowAnonymous]
    public async Task<IActionResult> ForgotPassword([FromBody] ForgotPasswordRequest request, CancellationToken ct)
    {
        var user = await _userManager.FindByEmailAsync(request.Email);
        string? token = null;

        if (user is not null)
        {
            token = await _userManager.GeneratePasswordResetTokenAsync(user);
            await _emailService.SendEmailAsync(
                user.Email!,
                "Reset your password",
                $"Password reset token for {user.Email}: {token}",
                ct);
        }

        return Ok(new
        {
            message = "If the account exists, a password reset email has been sent.",
            resetToken = (_env.IsDevelopment() && token is not null) ? token : null
        });
    }

    [HttpPost("reset-password")]
    [AllowAnonymous]
    public async Task<IActionResult> ResetPassword([FromBody] ResetPasswordRequest request, CancellationToken ct)
    {
        var user = await _userManager.FindByEmailAsync(request.Email);
        if (user is null)
        {
            return BadRequest(new ProblemDetails
            {
                Status = StatusCodes.Status400BadRequest,
                Title = "Password reset failed",
                Detail = "Invalid reset request."
            });
        }

        var result = await _userManager.ResetPasswordAsync(user, request.Token, request.NewPassword);
        if (!result.Succeeded)
        {
            return BadRequest(new ProblemDetails
            {
                Status = StatusCodes.Status400BadRequest,
                Title = "Password reset failed",
                Detail = string.Join("; ", result.Errors.Select(e => e.Description))
            });
        }

        await RevokeAllUserTokensAsync(user.Id, ct);
        _logger.LogInformation("Password reset completed for user {UserId}; all refresh tokens revoked", user.Id);

        return Ok(new { message = "Password has been reset successfully." });
    }

    [HttpPost("change-password")]
    [Authorize]
    public async Task<IActionResult> ChangePassword([FromBody] ChangePasswordRequest request)
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrWhiteSpace(userId))
        {
            return Unauthorized();
        }

        var user = await _userManager.FindByIdAsync(userId);
        if (user is null)
        {
            return NotFound();
        }

        var result = await _userManager.ChangePasswordAsync(user, request.CurrentPassword, request.NewPassword);
        if (!result.Succeeded)
        {
            return BadRequest(new ProblemDetails
            {
                Status = StatusCodes.Status400BadRequest,
                Title = "Password change failed",
                Detail = string.Join("; ", result.Errors.Select(e => e.Description))
            });
        }

        return Ok(new { message = "Password changed successfully." });
    }

    [HttpPost("refresh-token")]
    [AllowAnonymous]
    public async Task<ActionResult<AuthResponse>> RefreshToken([FromBody] RefreshTokenRequest? request, CancellationToken ct)
    {
        var tokenValue = Request.Cookies[RefreshTokenCookieName] ?? request?.RefreshToken;
        if (string.IsNullOrWhiteSpace(tokenValue))
        {
            return Unauthorized(new ProblemDetails
            {
                Status = StatusCodes.Status401Unauthorized,
                Title = "Refresh token missing",
                Detail = "No refresh token was provided."
            });
        }

        var storedToken = await _db.RefreshTokens
            .Include(t => t.User)
            .FirstOrDefaultAsync(t => t.Token == tokenValue, ct);

        if (storedToken is null)
        {
            return Unauthorized(new ProblemDetails
            {
                Status = StatusCodes.Status401Unauthorized,
                Title = "Invalid refresh token",
                Detail = "Refresh token was not recognized."
            });
        }

        if (storedToken.IsRevoked)
        {
            _logger.LogWarning("Detected reuse of revoked refresh token for user {UserId}. Revoking active sessions.", storedToken.UserId);
            await RevokeAllUserTokensAsync(storedToken.UserId, ct);
            return Unauthorized(new ProblemDetails
            {
                Status = StatusCodes.Status401Unauthorized,
                Title = "Token reuse detected",
                Detail = "Refresh token has already been revoked. Please sign in again."
            });
        }

        if (storedToken.IsExpired)
        {
            return Unauthorized(new ProblemDetails
            {
                Status = StatusCodes.Status401Unauthorized,
                Title = "Refresh token expired",
                Detail = "Refresh token has expired. Please sign in again."
            });
        }

        var newRefreshToken = _jwtTokenService.GenerateRefreshToken(storedToken.UserId);
        storedToken.RevokedAtUtc = DateTime.UtcNow;
        storedToken.ReplacedByToken = newRefreshToken.Token;

        _db.RefreshTokens.Add(newRefreshToken);
        await _db.SaveChangesAsync(ct);

        SetRefreshTokenCookie(newRefreshToken);

        var roles = await _userManager.GetRolesAsync(storedToken.User);
        var (accessToken, expiresAtUtc) = _jwtTokenService.GenerateAccessToken(storedToken.User, roles);

        return Ok(new AuthResponse(
            accessToken,
            expiresAtUtc,
            new UserProfileDto(
                storedToken.User.Id,
                storedToken.User.UserName ?? string.Empty,
                storedToken.User.Email ?? string.Empty,
                storedToken.User.FullName,
                roles.ToList())));
    }

    [HttpPost("revoke-token")]
    [Authorize]
    public async Task<IActionResult> RevokeToken([FromBody] RefreshTokenRequest? request, CancellationToken ct)
    {
        var tokenValue = Request.Cookies[RefreshTokenCookieName] ?? request?.RefreshToken;
        if (string.IsNullOrWhiteSpace(tokenValue))
        {
            return BadRequest(new ProblemDetails
            {
                Status = StatusCodes.Status400BadRequest,
                Title = "Token missing",
                Detail = "Refresh token is required."
            });
        }

        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        var storedToken = await _db.RefreshTokens
            .FirstOrDefaultAsync(t => t.Token == tokenValue && t.UserId == userId, ct);

        if (storedToken is null || !storedToken.IsActive)
        {
            return NotFound(new ProblemDetails
            {
                Status = StatusCodes.Status404NotFound,
                Title = "Token not found",
                Detail = "Active refresh token was not found."
            });
        }

        storedToken.RevokedAtUtc = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);

        Response.Cookies.Delete(RefreshTokenCookieName, new CookieOptions { Path = "/auth" });
        return Ok(new { message = "Token revoked." });
    }

    [HttpPost("logout")]
    [Authorize]
    public async Task<IActionResult> Logout(CancellationToken ct)
    {
        var tokenValue = Request.Cookies[RefreshTokenCookieName];
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);

        if (!string.IsNullOrWhiteSpace(tokenValue) && !string.IsNullOrWhiteSpace(userId))
        {
            var storedToken = await _db.RefreshTokens
                .FirstOrDefaultAsync(t => t.Token == tokenValue && t.UserId == userId, ct);

            if (storedToken is not null && storedToken.IsActive)
            {
                storedToken.RevokedAtUtc = DateTime.UtcNow;
                await _db.SaveChangesAsync(ct);
            }
        }

        Response.Cookies.Delete(RefreshTokenCookieName, new CookieOptions { Path = "/auth" });
        return Ok(new { message = "Logged out." });
    }

    [HttpGet("me")]
    [Authorize]
    public async Task<ActionResult<UserProfileDto>> Me()
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrWhiteSpace(userId))
        {
            return Unauthorized();
        }

        var user = await _userManager.FindByIdAsync(userId);
        if (user is null)
        {
            return NotFound();
        }

        var roles = await _userManager.GetRolesAsync(user);
        return Ok(new UserProfileDto(
            user.Id,
            user.UserName ?? string.Empty,
            user.Email ?? string.Empty,
            user.FullName,
            roles.ToList()));
    }

    private async Task<ActionResult<AuthResponse>> IssueTokensAsync(ApplicationUser user, CancellationToken ct)
    {
        var roles = await _userManager.GetRolesAsync(user);
        var (accessToken, expiresAtUtc) = _jwtTokenService.GenerateAccessToken(user, roles);
        var refreshToken = _jwtTokenService.GenerateRefreshToken(user.Id);

        _db.RefreshTokens.Add(refreshToken);
        await _db.SaveChangesAsync(ct);

        SetRefreshTokenCookie(refreshToken);

        return Ok(new AuthResponse(
            accessToken,
            expiresAtUtc,
            new UserProfileDto(
                user.Id,
                user.UserName ?? string.Empty,
                user.Email ?? string.Empty,
                user.FullName,
                roles.ToList())));
    }

    private void SetRefreshTokenCookie(RefreshToken refreshToken)
    {
        Response.Cookies.Append(RefreshTokenCookieName, refreshToken.Token, new CookieOptions
        {
            HttpOnly = true,
            Secure = Request.IsHttps,
            SameSite = SameSiteMode.Lax,
            Expires = refreshToken.ExpiresAtUtc,
            Path = "/auth"
        });
    }

    private async Task RevokeAllUserTokensAsync(string userId, CancellationToken ct)
    {
        var activeTokens = await _db.RefreshTokens
            .Where(t => t.UserId == userId && t.RevokedAtUtc == null && t.ExpiresAtUtc > DateTime.UtcNow)
            .ToListAsync(ct);

        var now = DateTime.UtcNow;
        foreach (var token in activeTokens)
        {
            token.RevokedAtUtc = now;
        }

        await _db.SaveChangesAsync(ct);
    }
}
