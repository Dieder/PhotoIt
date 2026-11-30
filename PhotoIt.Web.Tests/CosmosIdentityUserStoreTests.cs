using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using PhotoIt.Web.Data;
using PhotoIt.Web.Identity;
using Xunit;

namespace PhotoIt.Web.Tests;

public class CosmosIdentityUserStoreTests
{
    [Fact]
    public async Task GetRolesAsync_LoadsUserRoleAndRoleSeparately()
    {
        var options = new DbContextOptionsBuilder<AlbumWebContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        await using var context = new TestAlbumWebContext(options);
        var user = new ApplicationUser { Id = "user-1" };
        var role = new IdentityRole { Id = "role-1", Name = "Administrator" };
        context.Users.Add(user);
        context.Roles.Add(role);
        context.UserRoles.Add(new IdentityUserRole<string>
        {
            UserId = user.Id,
            RoleId = role.Id
        });
        await context.SaveChangesAsync();

        var store = new CosmosIdentityUserStore(context);

        var roleNames = await store.GetRolesAsync(user);

        Assert.Equal(["Administrator"], roleNames);
    }

    private sealed class TestAlbumWebContext(DbContextOptions<AlbumWebContext> options)
        : AlbumWebContext(options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);
            modelBuilder.Ignore<IdentityUserPasskey<string>>();
        }
    }
}
