using Pulumi;
using Pulumi.Keycloak;
using Pulumi.Keycloak.Inputs;

namespace KeycloakInfra;

public static class UsersSetup
{
    private sealed record DemoUserSpec(
        string Key,
        string Username,
        string Email,
        string FirstName,
        string LastName,
        string InitialPassword,
        Role Role);

    public static void Configure(Realm realm, ResourceServersResult resources)
    {
        DemoUserSpec[] users =
        [
            new("admin", "john.admin", "admin@shop.local", "John", "Admin", "Admin123!", resources.AdminRole),
            new("manager", "john.manager", "manager@shop.local", "John", "Manager", "Manager123!", resources.ManagerRole),
            new("user", "alice.user", "alice@shop.local", "Alice", "Customer", "User1234!", resources.UserRole),
            new("guest", "guest.visitor", "guest@shop.local", "Guest", "Visitor", "Guest1234!", resources.GuestRole)
        ];

        foreach (var spec in users)
        {
            var user = new User($"user-{spec.Key}", new UserArgs
            {
                RealmId = realm.Id,
                Username = spec.Username,
                Email = spec.Email,
                FirstName = spec.FirstName,
                LastName = spec.LastName,
                Enabled = true,
                EmailVerified = true,
                InitialPassword = new UserInitialPasswordArgs
                {
                    Value = spec.InitialPassword,
                    Temporary = true
                }
            });

            _ = new UserRoles($"user-roles-{spec.Key}", new UserRolesArgs
            {
                RealmId = realm.Id,
                UserId = user.Id,
                RoleIds = { spec.Role.Id }
            });
        }
    }
}
