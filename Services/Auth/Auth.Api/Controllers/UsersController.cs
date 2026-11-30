using System.Security.Claims;
using Auth.Api.Data;
using Auth.Api.Dtos;
using Auth.Api.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Auth.Api.Controllers;

[ApiController]
[Route("users")]
[Authorize]
public sealed class UsersController : ControllerBase
{
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly RoleManager<IdentityRole> _roleManager;
    private readonly ApplicationDbContext _db;

    public UsersController(
        UserManager<ApplicationUser> userManager,
        RoleManager<IdentityRole> roleManager,
        ApplicationDbContext db)
    {
        _userManager = userManager;
        _roleManager = roleManager;
        _db = db;
    }

    [HttpGet]
    [Authorize(Roles = "Admin")]
    public async Task<ActionResult<IReadOnlyList<UserDetailDto>>> GetAll(CancellationToken ct)
    {
        var users = await _userManager.Users
            .OrderBy(u => u.CreatedAtUtc)
            .ToListAsync(ct);

        var result = new List<UserDetailDto>(users.Count);
        foreach (var user in users)
        {
            var roles = await _userManager.GetRolesAsync(user);
            result.Add(MapToDetailDto(user, roles));
        }

        return Ok(result);
    }

    [HttpGet("{id}")]
    public async Task<ActionResult<UserDetailDto>> GetById(string id)
    {
        if (!IsOwnerOrAdmin(id))
        {
            return Forbid();
        }

        var user = await _userManager.FindByIdAsync(id);
        if (user is null)
        {
            return NotFound();
        }

        var roles = await _userManager.GetRolesAsync(user);
        return Ok(MapToDetailDto(user, roles));
    }

    [HttpPut("{id}")]
    public async Task<ActionResult<UserDetailDto>> Update(string id, [FromBody] UpdateUserProfileRequest request)
    {
        if (!IsOwnerOrAdmin(id))
        {
            return Forbid();
        }

        var user = await _userManager.FindByIdAsync(id);
        if (user is null)
        {
            return NotFound();
        }

        user.FullName = request.FullName;
        user.PhoneNumber = request.PhoneNumber;

        var result = await _userManager.UpdateAsync(user);
        if (!result.Succeeded)
        {
            return BadRequest(new ProblemDetails
            {
                Status = StatusCodes.Status400BadRequest,
                Title = "Profile update failed",
                Detail = string.Join("; ", result.Errors.Select(e => e.Description))
            });
        }

        var roles = await _userManager.GetRolesAsync(user);
        return Ok(MapToDetailDto(user, roles));
    }

    [HttpDelete("{id}")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> Delete(string id)
    {
        var user = await _userManager.FindByIdAsync(id);
        if (user is null)
        {
            return NotFound();
        }

        var result = await _userManager.DeleteAsync(user);
        if (!result.Succeeded)
        {
            return BadRequest(new ProblemDetails
            {
                Status = StatusCodes.Status400BadRequest,
                Title = "User deletion failed",
                Detail = string.Join("; ", result.Errors.Select(e => e.Description))
            });
        }

        return NoContent();
    }

    [HttpGet("{id}/refresh-tokens")]
    public async Task<ActionResult<IReadOnlyList<RefreshTokenHistoryDto>>> GetRefreshTokens(string id, CancellationToken ct)
    {
        if (!IsOwnerOrAdmin(id))
        {
            return Forbid();
        }

        var userExists = await _userManager.Users.AnyAsync(u => u.Id == id, ct);
        if (!userExists)
        {
            return NotFound();
        }

        var tokens = await _db.RefreshTokens
            .Where(t => t.UserId == id)
            .OrderByDescending(t => t.CreatedAtUtc)
            .Select(t => new RefreshTokenHistoryDto(
                t.Id,
                t.CreatedAtUtc,
                t.ExpiresAtUtc,
                t.RevokedAtUtc,
                t.RevokedAtUtc == null && t.ExpiresAtUtc > DateTime.UtcNow,
                t.ExpiresAtUtc <= DateTime.UtcNow,
                t.RevokedAtUtc != null))
            .ToListAsync(ct);

        return Ok(tokens);
    }

    [HttpGet("{id}/roles")]
    public async Task<ActionResult<IReadOnlyList<string>>> GetRoles(string id)
    {
        var user = await _userManager.FindByIdAsync(id);
        if (user is null)
        {
            return NotFound();
        }

        var roles = await _userManager.GetRolesAsync(user);
        return Ok(roles.ToList());
    }

    [HttpPost("{id}/roles")]
    [Authorize(Roles = "Admin")]
    public async Task<ActionResult<IReadOnlyList<string>>> AssignRole(string id, [FromBody] AssignRoleRequest request)
    {
        var user = await _userManager.FindByIdAsync(id);
        if (user is null)
        {
            return NotFound();
        }

        if (!await _roleManager.RoleExistsAsync(request.Role))
        {
            return BadRequest(new ProblemDetails
            {
                Status = StatusCodes.Status400BadRequest,
                Title = "Invalid role",
                Detail = $"Role '{request.Role}' does not exist."
            });
        }

        if (!await _userManager.IsInRoleAsync(user, request.Role))
        {
            var result = await _userManager.AddToRoleAsync(user, request.Role);
            if (!result.Succeeded)
            {
                return BadRequest(new ProblemDetails
                {
                    Status = StatusCodes.Status400BadRequest,
                    Title = "Role assignment failed",
                    Detail = string.Join("; ", result.Errors.Select(e => e.Description))
                });
            }
        }

        var roles = await _userManager.GetRolesAsync(user);
        return Ok(roles.ToList());
    }

    [HttpDelete("{id}/roles/{role}")]
    [Authorize(Roles = "Admin")]
    public async Task<ActionResult<IReadOnlyList<string>>> RemoveRole(string id, string role)
    {
        var user = await _userManager.FindByIdAsync(id);
        if (user is null)
        {
            return NotFound();
        }

        if (await _userManager.IsInRoleAsync(user, role))
        {
            var result = await _userManager.RemoveFromRoleAsync(user, role);
            if (!result.Succeeded)
            {
                return BadRequest(new ProblemDetails
                {
                    Status = StatusCodes.Status400BadRequest,
                    Title = "Role removal failed",
                    Detail = string.Join("; ", result.Errors.Select(e => e.Description))
                });
            }
        }

        var roles = await _userManager.GetRolesAsync(user);
        return Ok(roles.ToList());
    }

    private bool IsOwnerOrAdmin(string targetUserId)
    {
        var currentUserId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        return string.Equals(currentUserId, targetUserId, StringComparison.Ordinal) || User.IsInRole("Admin");
    }

    private static UserDetailDto MapToDetailDto(ApplicationUser user, IEnumerable<string> roles) =>
        new(
            user.Id,
            user.UserName ?? string.Empty,
            user.Email ?? string.Empty,
            user.FullName,
            user.PhoneNumber,
            user.EmailConfirmed,
            user.CreatedAtUtc,
            roles.ToList());
}
