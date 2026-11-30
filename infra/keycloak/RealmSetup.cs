using Pulumi.Keycloak;

namespace KeycloakInfra;

/// <summary>
/// Configures the core Keycloak realm for the SaaS E-Commerce platform.
/// </summary>
public static class RealmSetup
{
    public const string RealmName = "DevRealmDrivers";

    public static Realm CreateRealm() =>
        new("dev-realm-drivers", new RealmArgs
        {
            RealmName = RealmName,
            Enabled = true,
            DisplayName = "SaaS E-Commerce Dev Realm",
            RegistrationAllowed = true,
            ResetPasswordAllowed = true,
            RememberMe = true,
            LoginWithEmailAllowed = true,
            AccessTokenLifespan = "15m"
        });
}
