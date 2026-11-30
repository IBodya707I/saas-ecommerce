using System.ComponentModel.DataAnnotations;

namespace Auth.Api.Dtos;

public sealed record RegisterRequest(
    [Required, MinLength(3), MaxLength(50)] string UserName,
    [Required, EmailAddress] string Email,
    [Required, MinLength(8)] string Password,
    string? FullName = null);

public sealed record RegisterResponse(
    string UserId,
    string Email,
    string Message,
    string? VerificationToken = null);

public sealed record LoginRequest(
    [Required] string EmailOrUserName,
    [Required] string Password);

public sealed record RefreshTokenRequest(string? RefreshToken = null);

public sealed record VerifyEmailRequest(
    string? UserId,
    [EmailAddress] string? Email,
    [Required] string Token);

public sealed record ResendVerificationRequest(
    [Required, EmailAddress] string Email);

public sealed record ForgotPasswordRequest(
    [Required, EmailAddress] string Email);

public sealed record ResetPasswordRequest(
    [Required, EmailAddress] string Email,
    [Required] string Token,
    [Required, MinLength(8)] string NewPassword);

public sealed record ChangePasswordRequest(
    [Required] string CurrentPassword,
    [Required, MinLength(8)] string NewPassword);

public sealed record UserProfileDto(
    string Id,
    string UserName,
    string Email,
    string? FullName,
    IReadOnlyList<string> Roles);

public sealed record AuthResponse(
    string AccessToken,
    DateTime ExpiresAtUtc,
    UserProfileDto User);
