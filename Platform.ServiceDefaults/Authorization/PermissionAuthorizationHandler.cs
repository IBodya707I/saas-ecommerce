using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;

namespace Platform.ServiceDefaults.Authorization;

public sealed class PermissionAuthorizationHandler : AuthorizationHandler<PermissionRequirement>
{
    private static readonly Dictionary<string, string[]> RolePermissions = new(StringComparer.Ordinal)
    {
        ["orders:read"] = ["admin", "manager", "user"],
        ["orders:create"] = ["admin", "user"],
        ["orders:update"] = ["admin", "manager"],
        ["orders:delete"] = ["admin"],
        ["orders:approve"] = ["admin", "manager"],
        ["products:read"] = ["admin", "manager", "user", "guest"],
        ["products:create"] = ["admin"],
        ["products:update"] = ["admin", "manager"],
        ["products:delete"] = ["admin"],
        ["products:publish"] = ["admin", "manager"],
        ["payments:read"] = ["admin"],
        ["payments:process"] = ["admin"],
        ["payments:refund"] = ["admin"]
    };

    protected override Task HandleRequirementAsync(
        AuthorizationHandlerContext context,
        PermissionRequirement requirement)
    {
        if (context.User.Identity?.IsAuthenticated != true)
        {
            return Task.CompletedTask;
        }

        if (HasKeycloakAuthorizationClaim(context.User, requirement.Permission) ||
            HasDirectPermissionClaim(context.User, requirement.Permission) ||
            HasScopeAccess(context.User, requirement.Permission) ||
            HasRolePermission(context.User, requirement.Permission))
        {
            context.Succeed(requirement);
        }

        return Task.CompletedTask;
    }

    private static bool HasKeycloakAuthorizationClaim(ClaimsPrincipal user, string permission)
    {
        var raw = user.FindFirstValue("authorization");
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        try
        {
            using var doc = JsonDocument.Parse(raw);
            if (!doc.RootElement.TryGetProperty("permissions", out var perms) ||
                perms.ValueKind != JsonValueKind.Array)
            {
                return false;
            }

            foreach (var entry in perms.EnumerateArray())
            {
                if (entry.TryGetProperty("rsname", out var rs) &&
                    string.Equals(rs.GetString(), permission, StringComparison.Ordinal))
                {
                    return true;
                }

                if (entry.TryGetProperty("scopes", out var scopes) &&
                    scopes.ValueKind == JsonValueKind.Array)
                {
                    foreach (var s in scopes.EnumerateArray())
                    {
                        if (string.Equals(s.GetString(), permission, StringComparison.Ordinal))
                        {
                            return true;
                        }
                    }
                }
            }
        }
        catch (JsonException)
        {
        }

        return false;
    }

    private static bool HasDirectPermissionClaim(ClaimsPrincipal user, string permission) =>
        user.FindAll("permissions")
            .Concat(user.FindAll("permission"))
            .Any(c => string.Equals(c.Value, permission, StringComparison.Ordinal));

    private static bool HasScopeAccess(ClaimsPrincipal user, string permission)
    {
        var scopes = user.FindAll("scope")
            .SelectMany(c => c.Value.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            .ToHashSet(StringComparer.Ordinal);

        if (scopes.Contains(permission))
        {
            return true;
        }

        var colonIndex = permission.IndexOf(':');
        if (colonIndex <= 0)
        {
            return false;
        }

        var apiPrefix = permission[..colonIndex];
        return scopes.Contains($"{apiPrefix}_api");
    }

    private static bool HasRolePermission(ClaimsPrincipal user, string permission)
    {
        if (!RolePermissions.TryGetValue(permission, out var allowedRoles))
        {
            return false;
        }

        var userRoles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var claim in user.Claims)
        {
            if (claim.Type == ClaimTypes.Role ||
                claim.Type == "role" ||
                claim.Type == "roles")
            {
                userRoles.Add(claim.Value);
            }
        }

        var realmAccess = user.FindFirstValue("realm_access");
        if (!string.IsNullOrWhiteSpace(realmAccess))
        {
            try
            {
                using var doc = JsonDocument.Parse(realmAccess);
                if (doc.RootElement.TryGetProperty("roles", out var roles) &&
                    roles.ValueKind == JsonValueKind.Array)
                {
                    foreach (var r in roles.EnumerateArray())
                    {
                        var val = r.GetString();
                        if (!string.IsNullOrWhiteSpace(val))
                        {
                            userRoles.Add(val);
                        }
                    }
                }
            }
            catch (JsonException)
            {
            }
        }

        return allowedRoles.Any(userRoles.Contains);
    }
}
