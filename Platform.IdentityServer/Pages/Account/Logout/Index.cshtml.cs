using Duende.IdentityServer.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Platform.IdentityServer.Models;

namespace Platform.IdentityServer.Pages.Account.Logout;

[AllowAnonymous]
public class IndexModel : PageModel
{
    private readonly SignInManager<ApplicationUser> _signInManager;
    private readonly IIdentityServerInteractionService _interaction;

    public IndexModel(
        SignInManager<ApplicationUser> signInManager,
        IIdentityServerInteractionService interaction)
    {
        _signInManager = signInManager;
        _interaction = interaction;
    }

    [BindProperty]
    public string? LogoutId { get; set; }

    public bool ShowSignoutPrompt { get; set; }
    public string? PostLogoutRedirectUri { get; set; }
    public string? ClientName { get; set; }

    public async Task<IActionResult> OnGetAsync(string? logoutId = null)
    {
        LogoutId = logoutId;
        var context = await _interaction.GetLogoutContextAsync(logoutId, HttpContext.RequestAborted);

        if (User.Identity?.IsAuthenticated != true)
        {
            ShowSignoutPrompt = false;
            PostLogoutRedirectUri = context?.PostLogoutRedirectUri;
            ClientName = context?.ClientName;
            return Page();
        }

        if (context?.ShowSignoutPrompt == false)
        {
            return await OnPostAsync();
        }

        ShowSignoutPrompt = true;
        return Page();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        if (User.Identity?.IsAuthenticated == true)
        {
            await _signInManager.SignOutAsync();
        }

        var context = await _interaction.GetLogoutContextAsync(LogoutId, HttpContext.RequestAborted);
        ShowSignoutPrompt = false;
        PostLogoutRedirectUri = context?.PostLogoutRedirectUri;
        ClientName = context?.ClientName;

        if (!string.IsNullOrEmpty(PostLogoutRedirectUri))
        {
            return Redirect(PostLogoutRedirectUri);
        }

        return Page();
    }
}
