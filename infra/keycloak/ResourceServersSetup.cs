using Pulumi;
using Pulumi.Keycloak;
using Pulumi.Keycloak.OpenId;
using Pulumi.Keycloak.OpenId.Inputs;
using OidcClient = Pulumi.Keycloak.OpenId.Client;

namespace KeycloakInfra;

public sealed record ResourceServersResult(
    Role AdminRole,
    Role ManagerRole,
    Role UserRole,
    Role GuestRole,
    OidcClient OrdersApi,
    OidcClient ProductsApi,
    OidcClient PaymentsApi);

public sealed record PermissionRule(
    string Key,
    string ScopeName,
    string[] ResourceUris,
    string[] AllowedRoles);

public static class ResourceServersSetup
{
    public static ResourceServersResult Configure(Realm realm)
    {
        var adminRole = CreateRole(realm.Id, "admin", "Full platform administrator");
        var managerRole = CreateRole(realm.Id, "manager", "Store catalog and order manager");
        var userRole = CreateRole(realm.Id, "user", "Registered customer");
        var guestRole = CreateRole(realm.Id, "guest", "Read-only storefront visitor");

        var rolesByName = new Dictionary<string, Role>(StringComparer.Ordinal)
        {
            ["admin"] = adminRole,
            ["manager"] = managerRole,
            ["user"] = userRole,
            ["guest"] = guestRole
        };

        var ordersApi = CreateResourceServer(realm.Id, "orders-api", "Orders Microservice API");
        var productsApi = CreateResourceServer(realm.Id, "products-api", "Catalog Products Microservice API");
        var paymentsApi = CreateResourceServer(realm.Id, "payments-api", "Payments Microservice API");

        ConfigurePermissions(realm.Id, ordersApi, "orders", rolesByName,
        [
            new("read", "orders:read", ["/api/orders", "/api/orders/*"], ["admin", "manager", "user"]),
            new("create", "orders:create", ["/api/orders"], ["admin", "user"]),
            new("update", "orders:update", ["/api/orders/*"], ["admin", "manager"]),
            new("delete", "orders:delete", ["/api/orders/*"], ["admin"]),
            new("approve", "orders:approve", ["/api/orders/*/approve"], ["admin", "manager"])
        ]);

        ConfigurePermissions(realm.Id, productsApi, "products", rolesByName,
        [
            new("read", "products:read", ["/api/products", "/api/products/*"], ["admin", "manager", "user", "guest"]),
            new("create", "products:create", ["/api/products"], ["admin"]),
            new("update", "products:update", ["/api/products/*"], ["admin", "manager"]),
            new("delete", "products:delete", ["/api/products/*"], ["admin"]),
            new("publish", "products:publish", ["/api/products/*/publish"], ["admin", "manager"])
        ]);

        // Payments endpoints are strictly restricted to the admin role.
        ConfigurePermissions(realm.Id, paymentsApi, "payments", rolesByName,
        [
            new("read", "payments:read", ["/api/payments"], ["admin"]),
            new("process", "payments:process", ["/api/payments/process"], ["admin"]),
            new("refund", "payments:refund", ["/api/payments/refund"], ["admin"])
        ]);

        return new ResourceServersResult(
            adminRole,
            managerRole,
            userRole,
            guestRole,
            ordersApi,
            productsApi,
            paymentsApi);
    }

    private static Role CreateRole(Output<string> realmId, string name, string description) =>
        new($"role-{name}", new RoleArgs
        {
            RealmId = realmId,
            Name = name,
            Description = description
        });

    private static OidcClient CreateResourceServer(Output<string> realmId, string clientId, string displayName) =>
        new($"rs-{clientId}", new ClientArgs
        {
            RealmId = realmId,
            ClientId = clientId,
            Name = displayName,
            Enabled = true,
            AccessType = "CONFIDENTIAL",
            StandardFlowEnabled = false,
            DirectAccessGrantsEnabled = false,
            ServiceAccountsEnabled = true,
            Authorization = new ClientAuthorizationArgs
            {
                PolicyEnforcementMode = "ENFORCING",
                DecisionStrategy = "AFFIRMATIVE"
            }
        });

    private static void ConfigurePermissions(
        Output<string> realmId,
        OidcClient resourceServer,
        string prefix,
        IReadOnlyDictionary<string, Role> rolesByName,
        PermissionRule[] rules)
    {
        var rolePolicies = new Dictionary<string, ClientRolePolicy>(StringComparer.Ordinal);
        foreach (var roleName in rules.SelectMany(r => r.AllowedRoles).Distinct(StringComparer.Ordinal))
        {
            var role = rolesByName[roleName];
            rolePolicies[roleName] = new ClientRolePolicy($"{prefix}-policy-{roleName}", new ClientRolePolicyArgs
            {
                RealmId = realmId,
                ResourceServerId = resourceServer.ResourceServerId,
                Name = $"{prefix}-require-{roleName}",
                DecisionStrategy = "UNANIMOUS",
                Logic = "POSITIVE",
                Type = "role",
                Roles =
                {
                    new ClientRolePolicyRoleArgs
                    {
                        Id = role.Id,
                        Required = true
                    }
                }
            });
        }

        foreach (var rule in rules)
        {
            var scope = new ClientAuthorizationScope($"{prefix}-scope-{rule.Key}", new ClientAuthorizationScopeArgs
            {
                RealmId = realmId,
                ResourceServerId = resourceServer.ResourceServerId,
                Name = rule.ScopeName,
                DisplayName = rule.ScopeName
            });

            var resource = new ClientAuthorizationResource($"{prefix}-res-{rule.Key}", new ClientAuthorizationResourceArgs
            {
                RealmId = realmId,
                ResourceServerId = resourceServer.ResourceServerId,
                Name = $"{prefix}-{rule.Key}-resource",
                Uris = rule.ResourceUris,
                Scopes = { scope.Name }
            });

            var policyIds = new InputList<string>();
            foreach (var roleName in rule.AllowedRoles)
            {
                policyIds.Add(rolePolicies[roleName].Id);
            }

            _ = new ClientAuthorizationPermission($"{prefix}-perm-{rule.Key}", new ClientAuthorizationPermissionArgs
            {
                RealmId = realmId,
                ResourceServerId = resourceServer.ResourceServerId,
                Name = $"{rule.ScopeName}-permission",
                Type = "scope",
                DecisionStrategy = "AFFIRMATIVE",
                Resources = { resource.Id },
                Scopes = { scope.Id },
                Policies = policyIds
            });
        }
    }
}
