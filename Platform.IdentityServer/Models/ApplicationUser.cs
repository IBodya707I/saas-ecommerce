using Microsoft.AspNetCore.Identity;

namespace Platform.IdentityServer.Models;

public class ApplicationUser : IdentityUser
{
    public string? FullName { get; set; }
}
