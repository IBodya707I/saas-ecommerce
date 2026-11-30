using System.Net.Http.Headers;

namespace Platform.Aggregator.Auth;

public sealed class ClientCredentialsAuthHandler : DelegatingHandler
{
    private readonly IIdentityServerTokenService _tokenService;

    public ClientCredentialsAuthHandler(IIdentityServerTokenService tokenService)
    {
        _tokenService = tokenService;
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (request.Headers.Authorization is null)
        {
            var token = await _tokenService.GetAccessTokenAsync(cancellationToken);
            if (!string.IsNullOrEmpty(token))
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            }
        }

        return await base.SendAsync(request, cancellationToken);
    }
}
