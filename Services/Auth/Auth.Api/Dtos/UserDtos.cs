using System.ComponentModel.DataAnnotations;

namespace Auth.Api.Dtos;

public sealed record UpdateUserProfileRequest(
    [MaxLength(100)] string? FullName,
    [Phone] string? PhoneNumber);

public sealed record AssignRoleRequest(
    [Required] string Role);

public sealed record RefreshTokenHistoryDto(
    Guid Id,
    DateTime CreatedAtUtc,
    DateTime ExpiresAtUtc,
    DateTime? RevokedAtUtc,
    bool IsActive,
    bool IsExpired,
    bool IsRevoked);

public sealed record UserDetailDto(
    string Id,
    string UserName,
    string Email,
    string? FullName,
    string? PhoneNumber,
    bool EmailConfirmed,
    DateTime CreatedAtUtc,
    IReadOnlyList<string> Roles);
