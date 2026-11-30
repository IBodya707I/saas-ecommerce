using Duende.IdentityServer.EntityFramework.DbContexts;
using Duende.IdentityServer.EntityFramework.Mappers;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Platform.IdentityServer.Models;

namespace Platform.IdentityServer.Data;

public static class SeedData
{
    public static readonly string[] DefaultRoles = ["Admin", "Manager", "User", "Guest"];

    public static async Task EnsureSeedDataAsync(IServiceProvider services)
    {
        using var scope = services.CreateScope();

        var persistedGrantDb = scope.ServiceProvider.GetRequiredService<PersistedGrantDbContext>();
        await persistedGrantDb.Database.MigrateAsync();

        var configDb = scope.ServiceProvider.GetRequiredService<ConfigurationDbContext>();
        await configDb.Database.MigrateAsync();

        var appDb = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        await appDb.Database.MigrateAsync();

        await EnsureConfigurationSeedAsync(configDb);
        await EnsureUsersSeedAsync(
            scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>(),
            scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>());
    }

    private static async Task EnsureConfigurationSeedAsync(ConfigurationDbContext context)
    {
        if (!await context.Clients.AnyAsync())
        {
            foreach (var client in Config.Clients)
            {
                context.Clients.Add(client.ToEntity());
            }

            await context.SaveChangesAsync();
        }

        if (!await context.IdentityResources.AnyAsync())
        {
            foreach (var resource in Config.IdentityResources)
            {
                context.IdentityResources.Add(resource.ToEntity());
            }

            await context.SaveChangesAsync();
        }

        if (!await context.ApiScopes.AnyAsync())
        {
            foreach (var apiScope in Config.ApiScopes)
            {
                context.ApiScopes.Add(apiScope.ToEntity());
            }

            await context.SaveChangesAsync();
        }

        if (!await context.ApiResources.AnyAsync())
        {
            foreach (var apiResource in Config.ApiResources)
            {
                context.ApiResources.Add(apiResource.ToEntity());
            }

            await context.SaveChangesAsync();
        }
    }

    private static async Task EnsureUsersSeedAsync(
        RoleManager<IdentityRole> roleManager,
        UserManager<ApplicationUser> userManager)
    {
        foreach (var role in DefaultRoles)
        {
            if (!await roleManager.RoleExistsAsync(role))
            {
                await roleManager.CreateAsync(new IdentityRole(role));
            }
        }

        await EnsureUserAsync(userManager, "admin", "admin@shop.local", "Admin123!", "Platform Admin", "Admin");
        await EnsureUserAsync(userManager, "manager", "manager@shop.local", "Manager123!", "Store Manager", "Manager");
        await EnsureUserAsync(userManager, "alice", "alice@shop.local", "Alice123!", "Alice Smith", "User");
        await EnsureUserAsync(userManager, "guest", "guest@shop.local", "Guest123!", "Guest Visitor", "Guest");
    }

    private static async Task EnsureUserAsync(
        UserManager<ApplicationUser> userManager,
        string userName,
        string email,
        string password,
        string fullName,
        string role)
    {
        if (await userManager.FindByNameAsync(userName) is not null)
        {
            return;
        }

        var user = new ApplicationUser
        {
            UserName = userName,
            Email = email,
            FullName = fullName,
            EmailConfirmed = true
        };

        var result = await userManager.CreateAsync(user, password);
        if (result.Succeeded)
        {
            await userManager.AddToRoleAsync(user, role);
        }
    }
}
