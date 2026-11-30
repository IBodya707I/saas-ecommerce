using Microsoft.AspNetCore.Authorization;

namespace Platform.ServiceDefaults.Authorization;

[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = true)]
public sealed class RequirePermissionAttribute : AuthorizeAttribute
{
    public const string PolicyPrefix = "Permission:";

    public RequirePermissionAttribute(string permission)
    {
        Policy = $"{PolicyPrefix}{permission}";
        AuthenticationSchemes = "Bearer,IdentityServer,Keycloak";
    }
}
