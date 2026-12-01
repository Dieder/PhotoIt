using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using PhotoIt.Web.Data;

namespace PhotoIt.Web.Identity;

public sealed class CosmosIdentityUserStore(AlbumWebContext context)
    : UserStore<ApplicationUser, IdentityRole, AlbumWebContext>(context)
{
    public override async Task<IList<string>> GetRolesAsync(
        ApplicationUser user,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(user);
        cancellationToken.ThrowIfCancellationRequested();

        var roleIds = await Context.UserRoles
            .Where(userRole => userRole.UserId == user.Id)
            .Select(userRole => userRole.RoleId)
            .ToListAsync(cancellationToken);

        var roleNames = new List<string>(roleIds.Count);
        foreach (var roleId in roleIds)
        {
            var roleName = await Context.Roles
                .Where(role => role.Id == roleId)
                .Select(role => role.Name)
                .SingleOrDefaultAsync(cancellationToken);

            if (roleName is not null)
                roleNames.Add(roleName);
        }

        return roleNames;
    }
}
