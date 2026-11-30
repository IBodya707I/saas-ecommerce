using System.Text.Json.Serialization;

namespace Platform.Aggregator.Auth;

public interface IIdentityServerTokenService
{
    Task<string?> GetAccessTokenAsync(CancellationToken ct = default);
}

public sealed class IdentityServerTokenService : IIdentityServerTokenService
{
    private readonly HttpClient _httpClient;
    private readonly IConfiguration _configuration;
    private readonly ILogger<IdentityServerTokenService> _logger;
    private readonly SemaphoreSlim _lock = new(1, 1);

    private string? _cachedToken;
    private DateTime _expiresAtUtc = DateTime.MinValue;

    public IdentityServerTokenService(
        HttpClient httpClient,
        IConfiguration configuration,
        ILogger<IdentityServerTokenService> logger)
    {
        _httpClient = httpClient;
        _configuration = configuration;
        _logger = logger;
    }

    public async Task<string?> GetAccessTokenAsync(CancellationToken ct = default)
    {
        if (!string.IsNullOrEmpty(_cachedToken) && DateTime.UtcNow < _expiresAtUtc.AddSeconds(-30))
        {
            return _cachedToken;
        }

        await _lock.WaitAsync(ct);
        try
        {
            if (!string.IsNullOrEmpty(_cachedToken) && DateTime.UtcNow < _expiresAtUtc.AddSeconds(-30))
            {
                return _cachedToken;
            }

            var clientId = _configuration["IdentityServer:ClientId"] ?? "aggregator_service";
            var clientSecret = _configuration["IdentityServer:ClientSecret"] ?? "aggregator_secret";
            var scope = _configuration["IdentityServer:Scope"] ?? "orders_api orders.read products_api";

            using var content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["grant_type"] = "client_credentials",
                ["client_id"] = clientId,
                ["client_secret"] = clientSecret,
                ["scope"] = scope
            });

            var response = await _httpClient.PostAsync("/connect/token", content, ct);
            if (!response.IsSuccessStatusCode)
            {
                _logger.LogWarning("Failed to acquire Client Credentials token from IdentityServer: {StatusCode}", response.StatusCode);
                return null;
            }

            var payload = await response.Content.ReadFromJsonAsync<TokenResponse>(cancellationToken: ct);
            if (payload is null || string.IsNullOrEmpty(payload.AccessToken))
            {
                return null;
            }

            _cachedToken = payload.AccessToken;
            _expiresAtUtc = DateTime.UtcNow.AddSeconds(payload.ExpiresIn);
            return _cachedToken;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "IdentityServer token endpoint unavailable; proceeding without M2M token");
            return null;
        }
        finally
        {
            _lock.Release();
        }
    }

    private sealed record TokenResponse(
        [property: JsonPropertyName("access_token")] string AccessToken,
        [property: JsonPropertyName("expires_in")] int ExpiresIn);
}
