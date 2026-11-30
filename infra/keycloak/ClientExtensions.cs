using Pulumi;
using Pulumi.Keycloak.OpenId;
using OidcClient = Pulumi.Keycloak.OpenId.Client;

namespace KeycloakInfra;

/// <summary>
/// Fluent extension methods for attaching audiences, default scopes, and claim mappers to Keycloak clients.
/// </summary>
public static class ClientExtensions
{
    public static OidcClient WithAudienceMapper(
        this OidcClient client,
        Output<string> realmId,
        string resourceName,
        string includedClientAudience)
    {
        _ = new AudienceProtocolMapper(resourceName, new AudienceProtocolMapperArgs
        {
            RealmId = realmId,
            ClientId = client.Id,
            Name = $"aud-{includedClientAudience}",
            IncludedClientAudience = includedClientAudience,
            AddToIdToken = false,
            AddToAccessToken = true
        });

        return client;
    }

    public static OidcClient WithApiAudiences(
        this OidcClient client,
        Output<string> realmId,
        string clientPrefix,
        params string[] audiences)
    {
        foreach (var audience in audiences)
        {
            client.WithAudienceMapper(realmId, $"{clientPrefix}-aud-{audience}", audience);
        }

        return client;
    }

    public static OidcClient WithDefaultScopes(
        this OidcClient client,
        Output<string> realmId,
        string resourceName,
        params string[] scopes)
    {
        _ = new ClientDefaultScopes(resourceName, new ClientDefaultScopesArgs
        {
            RealmId = realmId,
            ClientId = client.Id,
            DefaultScopes = scopes
        });

        return client;
    }

    public static OidcClient WithRealmRolesClaimMapper(
        this OidcClient client,
        Output<string> realmId,
        string resourceName)
    {
        _ = new UserRealmRoleProtocolMapper(resourceName, new UserRealmRoleProtocolMapperArgs
        {
            RealmId = realmId,
            ClientId = client.Id,
            Name = "realm-roles-claim",
            ClaimName = "roles",
            Multivalued = true,
            AddToIdToken = true,
            AddToAccessToken = true,
            AddToUserinfo = true
        });

        return client;
    }
}
