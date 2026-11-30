using Pulumi;

namespace KeycloakInfra;

public sealed class KeycloakStack : Stack
{
    public KeycloakStack()
    {
        var realm = RealmSetup.CreateRealm();
        var resourceServers = ResourceServersSetup.Configure(realm);

        string[] apiAudiences = ["orders-api", "products-api", "payments-api"];
        string[] defaultScopes = ["openid", "profile", "email", "roles"];

        var postmanClient = ClientFactory.CreateAuthCodeClient(
                realm.Id,
                "client-orders-postman",
                "orders-postman",
                "Postman API Testing Client",
                ["https://oauth.pstmn.io/v1/callback", "http://localhost:5000/*"],
                ["*"])
            .WithApiAudiences(realm.Id, "postman", apiAudiences)
            .WithDefaultScopes(realm.Id, "postman-default-scopes", defaultScopes)
            .WithRealmRolesClaimMapper(realm.Id, "postman-roles-mapper");

        var swaggerClient = ClientFactory.CreatePublicPkceClient(
                realm.Id,
                "client-orders-swagger",
                "orders-swagger",
                "Swagger UI PKCE Client",
                ["http://localhost:5000/swagger/oauth2-redirect.html", "http://localhost:*/swagger/oauth2-redirect.html"],
                ["*"])
            .WithApiAudiences(realm.Id, "swagger", apiAudiences)
            .WithDefaultScopes(realm.Id, "swagger-default-scopes", defaultScopes)
            .WithRealmRolesClaimMapper(realm.Id, "swagger-roles-mapper");

        var aggregatorClient = ClientFactory.CreateClientCredentialsClient(
                realm.Id,
                "client-aggregator-m2m",
                "aggregator-m2m",
                "Platform Aggregator M2M Client")
            .WithApiAudiences(realm.Id, "aggregator", apiAudiences)
            .WithDefaultScopes(realm.Id, "aggregator-default-scopes", "roles")
            .WithRealmRolesClaimMapper(realm.Id, "aggregator-roles-mapper");

        UsersSetup.Configure(realm, resourceServers);

        var config = new Config("keycloak");
        var keycloakUrl = config.Get("url") ?? "http://localhost:8080";

        RealmName = realm.RealmName;
        RealmUrl = Output.Format($"{keycloakUrl}/realms/{realm.RealmName}");
        AdminConsoleUrl = Output.Create($"{keycloakUrl}/admin/master/console/#/{RealmSetup.RealmName}");

        OrdersApiClientId = resourceServers.OrdersApi.ClientId;
        ProductsApiClientId = resourceServers.ProductsApi.ClientId;
        PaymentsApiClientId = resourceServers.PaymentsApi.ClientId;

        PostmanClientId = postmanClient.ClientId;
        PostmanClientSecret = postmanClient.ClientSecret;
        SwaggerClientId = swaggerClient.ClientId;
        AggregatorClientId = aggregatorClient.ClientId;
        AggregatorClientSecret = aggregatorClient.ClientSecret;
    }

    [Output]
    public Output<string> RealmName { get; set; }

    [Output]
    public Output<string> RealmUrl { get; set; }

    [Output]
    public Output<string> AdminConsoleUrl { get; set; }

    [Output]
    public Output<string> OrdersApiClientId { get; set; }

    [Output]
    public Output<string> ProductsApiClientId { get; set; }

    [Output]
    public Output<string> PaymentsApiClientId { get; set; }

    [Output]
    public Output<string> PostmanClientId { get; set; }

    [Output]
    public Output<string> PostmanClientSecret { get; set; }

    [Output]
    public Output<string> SwaggerClientId { get; set; }

    [Output]
    public Output<string> AggregatorClientId { get; set; }

    [Output]
    public Output<string> AggregatorClientSecret { get; set; }
}
