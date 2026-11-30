using Pulumi;
using Pulumi.Keycloak.OpenId;
using OidcClient = Pulumi.Keycloak.OpenId.Client;

namespace KeycloakInfra;

/// <summary>
/// Factory methods for creating standardized Keycloak OpenID Connect clients.
/// </summary>
public static class ClientFactory
{
    public static OidcClient CreateAuthCodeClient(
        Output<string> realmId,
        string resourceName,
        string clientId,
        string displayName,
        string[] redirectUris,
        string[] webOrigins) =>
        new(resourceName, new ClientArgs
        {
            RealmId = realmId,
            ClientId = clientId,
            Name = displayName,
            Enabled = true,
            AccessType = "CONFIDENTIAL",
            StandardFlowEnabled = true,
            DirectAccessGrantsEnabled = true,
            ServiceAccountsEnabled = false,
            ValidRedirectUris = redirectUris,
            WebOrigins = webOrigins
        });

    public static OidcClient CreatePublicPkceClient(
        Output<string> realmId,
        string resourceName,
        string clientId,
        string displayName,
        string[] redirectUris,
        string[] webOrigins) =>
        new(resourceName, new ClientArgs
        {
            RealmId = realmId,
            ClientId = clientId,
            Name = displayName,
            Enabled = true,
            AccessType = "PUBLIC",
            StandardFlowEnabled = true,
            DirectAccessGrantsEnabled = true,
            PkceCodeChallengeMethod = "S256",
            ValidRedirectUris = redirectUris,
            WebOrigins = webOrigins
        });

    public static OidcClient CreateClientCredentialsClient(
        Output<string> realmId,
        string resourceName,
        string clientId,
        string displayName) =>
        new(resourceName, new ClientArgs
        {
            RealmId = realmId,
            ClientId = clientId,
            Name = displayName,
            Enabled = true,
            AccessType = "CONFIDENTIAL",
            StandardFlowEnabled = false,
            DirectAccessGrantsEnabled = false,
            ServiceAccountsEnabled = true
        });
}
