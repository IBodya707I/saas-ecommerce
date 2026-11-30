using Duende.IdentityServer.Models;
using Duende.IdentityServer.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Platform.IdentityServer.Pages.Consent;

[Authorize]
public class IndexModel : PageModel
{
    private readonly IIdentityServerInteractionService _interaction;

    public IndexModel(IIdentityServerInteractionService interaction)
    {
        _interaction = interaction;
    }

    [BindProperty]
    public ConsentInput Input { get; set; } = new();

    public string ClientName { get; set; } = string.Empty;
    public IReadOnlyList<string> Scopes { get; set; } = [];

    public async Task<IActionResult> OnGetAsync(string returnUrl)
    {
        var context = await _interaction.GetAuthorizationContextAsync(returnUrl, HttpContext.RequestAborted);
        if (context is null)
        {
            return Redirect("~/");
        }

        ClientName = context.Client.ClientName ?? context.Client.ClientId;
        Scopes = context.ValidatedResources.RawScopeValues.ToList();
        Input = new ConsentInput
        {
            ReturnUrl = returnUrl,
            ScopesConsented = Scopes.ToList(),
            RememberConsent = true
        };

        return Page();
    }

    public async Task<IActionResult> OnPostAsync(string? button)
    {
        var context = await _interaction.GetAuthorizationContextAsync(Input.ReturnUrl, HttpContext.RequestAborted);
        if (context is null)
        {
            return Redirect("~/");
        }

        ConsentResponse response;
        if (button == "yes")
        {
            response = new ConsentResponse
            {
                RememberConsent = Input.RememberConsent,
                ScopesValuesConsented = Input.ScopesConsented
            };
        }
        else
        {
            response = new ConsentResponse { Error = InteractionError.AccessDenied };
        }

        await _interaction.GrantConsentAsync(context, response, HttpContext.RequestAborted);
        return Redirect(Input.ReturnUrl ?? "~/");
    }

    public sealed class ConsentInput
    {
        public string? ReturnUrl { get; set; }
        public List<string> ScopesConsented { get; set; } = [];
        public bool RememberConsent { get; set; } = true;
    }
}
