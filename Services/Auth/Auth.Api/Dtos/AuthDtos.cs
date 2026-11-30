using System.ComponentModel.DataAnnotations;

namespace Auth.Api.Dtos;

public sealed record RegisterRequest(
    [Required, MinLength(3), MaxLength(50)] string UserName,
    [Required, EmailAddress] string Email,
    [Required, MinLength(8)] string Password,
    string? FullName = null);

public sealed record LoginRequest(
    [Required] string EmailOrUserName,
    [Required] string Password);

public sealed record RefreshTokenRequest(string? RefreshToken = null);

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
