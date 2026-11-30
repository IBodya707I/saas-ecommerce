using Duende.IdentityServer.Models;

namespace Platform.IdentityServer;

public static class Config
{
    public static IEnumerable<IdentityResource> IdentityResources =>
    [
        new IdentityResources.OpenId(),
        new IdentityResources.Profile()
    ];

    public static IEnumerable<ApiScope> ApiScopes =>
    [
        new ApiScope("orders.read", "Read orders"),
        new ApiScope("orders.write", "Create and modify orders"),
        new ApiScope("orders_api", "Orders Service API"),
        new ApiScope("products_api", "Products Catalog API"),
        new ApiScope("payments_api", "Payments Service API")
    ];

    public static IEnumerable<ApiResource> ApiResources =>
    [
        new ApiResource("orders_api", "Orders Service API")
        {
            Scopes = { "orders_api", "orders.read", "orders.write" }
        },
        new ApiResource("products_api", "Products Catalog API")
        {
            Scopes = { "products_api" }
        },
        new ApiResource("payments_api", "Payments Service API")
        {
            Scopes = { "payments_api" }
        }
    ];

    public static IEnumerable<Client> Clients =>
    [
        new Client
        {
            ClientId = "postman",
            ClientName = "Postman Authorization Code Client",
            AllowedGrantTypes = GrantTypes.Code,
            ClientSecrets = { new Secret("secret".Sha256()) },
            RedirectUris = { "https://oauth.pstmn.io/v1/callback" },
            AllowedScopes =
            {
                "openid",
                "profile",
                "orders_api",
                "orders.read",
                "orders.write",
                "products_api",
                "payments_api"
            },
            AllowOfflineAccess = true
        },
        new Client
        {
            ClientId = "aggregator_service",
            ClientName = "Platform Aggregator Service",
            AllowedGrantTypes = GrantTypes.ClientCredentials,
            ClientSecrets = { new Secret("aggregator_secret".Sha256()) },
            AllowedScopes = { "orders_api", "orders.read", "products_api" }
        },
        new Client
        {
            ClientId = "swagger",
            ClientName = "Swagger UI Public PKCE Client",
            AllowedGrantTypes = GrantTypes.Code,
            RequirePkce = true,
            RequireClientSecret = false,
            RedirectUris =
            {
                "https://localhost:5001/swagger/oauth2-redirect.html",
                "http://localhost:5000/swagger/oauth2-redirect.html"
            },
            AllowedScopes = { "openid", "profile", "orders_api", "orders.read", "products_api" }
        }
    ];
}
