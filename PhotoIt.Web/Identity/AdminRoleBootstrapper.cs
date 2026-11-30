using Microsoft.AspNetCore.Identity;
using PhotoIt.Web.Data;

namespace PhotoIt.Web.Identity;

public sealed class AdminRoleBootstrapper(
    RoleManager<IdentityRole> roleManager,
    UserManager<ApplicationUser> userManager)
{
    public const string AdministratorRole = "Administrator";

    public async Task EnsureAdministratorRoleAsync(string? bootstrapUserId)
    {
        if (!await roleManager.RoleExistsAsync(AdministratorRole))
        {
            var createRoleResult = await roleManager.CreateAsync(new IdentityRole(AdministratorRole));
            if (!createRoleResult.Succeeded &&
                !await roleManager.RoleExistsAsync(AdministratorRole))
            {
                throw new InvalidOperationException("Unable to create the Administrator role.");
            }
        }

        if (string.IsNullOrWhiteSpace(bootstrapUserId))
            return;

        var user = await userManager.FindByIdAsync(bootstrapUserId);
        if (user is null)
            throw new InvalidOperationException("AdminBootstrap:UserId must identify an existing account.");

        if (!await userManager.IsEmailConfirmedAsync(user))
            throw new InvalidOperationException("AdminBootstrap:UserId must identify an email-confirmed account.");

        if (await userManager.IsInRoleAsync(user, AdministratorRole))
            return;

        var addToRoleResult = await userManager.AddToRoleAsync(user, AdministratorRole);
        if (!addToRoleResult.Succeeded &&
            !await userManager.IsInRoleAsync(user, AdministratorRole))
        {
            throw new InvalidOperationException("Unable to assign the Administrator role to the configured account.");
        }
    }
}
