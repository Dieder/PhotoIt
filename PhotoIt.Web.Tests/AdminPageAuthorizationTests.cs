using System.Reflection;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.HtmlRendering.Infrastructure;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using PhotoIt.Data;
using PhotoIt.Web.Components.Layout;
using PhotoIt.Web.Components.Pages;
using PhotoIt.Web.Data;
using PhotoIt.Web.Identity;
using Xunit;

namespace PhotoIt.Web.Tests;

public class AdminPageAuthorizationTests
{
    [Fact]
    public void AdminPage_RequiresAdministratorRole()
    {
        var authorization = typeof(Admin).GetCustomAttribute<AuthorizeAttribute>();

        Assert.NotNull(authorization);
        Assert.Equal("Administrator", authorization.Roles);
    }

    [Fact]
    public void AdminPage_IsRoutedAtAdminPath()
    {
        var route = typeof(Admin).GetCustomAttribute<RouteAttribute>();

        Assert.NotNull(route);
        Assert.Equal("/admin", route.Template);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AdminNavigation_IsVisibleOnlyToAdministrators(bool isAdmin)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAuthorizationCore();
        services.AddSingleton<NavigationManager, TestNavigationManager>();
        await using var provider = services.BuildServiceProvider();
        await using var renderer = new HtmlRenderer(provider, provider.GetRequiredService<ILoggerFactory>());
        var claims = isAdmin ? new[] { new Claim(ClaimTypes.Role, "Administrator") } : [];
        var state = Task.FromResult(new AuthenticationState(new ClaimsPrincipal(new ClaimsIdentity(claims, "test"))));
        var parameters = ParameterView.FromDictionary(new Dictionary<string, object?>
        {
            ["Value"] = state,
            ["ChildContent"] = (RenderFragment)(builder =>
            {
                builder.OpenComponent<NavMenu>(0);
                builder.CloseComponent();
            }),
        });

        var html = await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var result = await renderer.RenderComponentAsync<CascadingValue<Task<AuthenticationState>>>(parameters);
            return result.ToHtmlString();
        });

        if (isAdmin)
            Assert.Contains("href=\"admin\"", html);
        else
            Assert.DoesNotContain("href=\"admin\"", html);
    }

    [Fact]
    public async Task SelfLock_IsRejectedWithoutMutatingOrPersistingUser()
    {
        await using var fixture = new AdminTestServices(Administrator());
        await fixture.SeedAsync();
        var user = await fixture.Context.Users.SingleAsync(user => user.Id == "administrator");
        var saves = fixture.Context.SaveCount;
        var securityStamp = user.SecurityStamp;

        var result = await fixture.AdminService.LockUserAsync(user.Id);

        Assert.False(result.Succeeded);
        var error = Assert.Single(result.Errors);
        Assert.Equal("SelfLockout", error.Code);
        Assert.Equal("You cannot lock your own account.", error.Description);
        Assert.False(user.LockoutEnabled);
        Assert.Null(user.LockoutEnd);
        Assert.Equal(securityStamp, user.SecurityStamp);
        Assert.Equal(EntityState.Unchanged, fixture.Context.Entry(user).State);
        Assert.Equal(saves, fixture.Context.SaveCount);
    }

    [Fact]
    public async Task OtherUser_CanStillBeLockedAndUnlocked()
    {
        await using var fixture = new AdminTestServices(Administrator());
        await fixture.SeedAsync();

        Assert.True((await fixture.AdminService.LockUserAsync("other-user")).Succeeded);

        fixture.Context.ChangeTracker.Clear();
        var locked = await fixture.Context.Users.SingleAsync(user => user.Id == "other-user");
        Assert.True(locked.LockoutEnabled);
        Assert.Equal(DateTimeOffset.MaxValue, locked.LockoutEnd);
        Assert.Null((await fixture.Context.Users.SingleAsync(user => user.Id == "administrator")).LockoutEnd);

        Assert.True((await fixture.AdminService.UnlockUserAsync("other-user")).Succeeded);

        fixture.Context.ChangeTracker.Clear();
        Assert.Null((await fixture.Context.Users.SingleAsync(user => user.Id == "other-user")).LockoutEnd);
    }

    [Theory]
    [InlineData(false, true, true)]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]
    public async Task Lock_RequiresAuthenticatedAdministratorWithStableIdentity(
        bool authenticated, bool administrator, bool hasUserId)
    {
        var claims = new List<Claim>
        {
            new(ClaimTypes.Name, "administrator"),
            new("email", "administrator")
        };
        if (hasUserId)
            claims.Add(new Claim(ClaimTypes.NameIdentifier, "administrator"));
        if (administrator)
            claims.Add(new Claim(ClaimTypes.Role, "Administrator"));
        var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, authenticated ? "test" : null));
        await using var fixture = new AdminTestServices(principal);
        await fixture.SeedAsync();
        var saves = fixture.Context.SaveCount;

        var result = await fixture.AdminService.LockUserAsync("other-user");

        Assert.False(result.Succeeded);
        Assert.Equal("Unauthorized", Assert.Single(result.Errors).Code);
        var user = await fixture.Context.Users.SingleAsync(user => user.Id == "other-user");
        Assert.False(user.LockoutEnabled);
        Assert.Null(user.LockoutEnd);
        Assert.Equal(saves, fixture.Context.SaveCount);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AdminUserActions_DisableOnlySelfLockAndAllowSelfUnlock(bool selfLocked)
    {
        await using var fixture = new AdminTestServices(Administrator());
        await fixture.SeedAsync(selfLocked);
        await using var renderer = new AdminHtmlRenderer(
            fixture.Services, fixture.Services.GetRequiredService<ILoggerFactory>());

        var html = await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var result = renderer.BeginRenderingComponent(typeof(Admin), ParameterView.Empty);
            await result.QuiescenceTask;
            return result.ToHtmlString();
        });
        var selfRow = GetUserRow(html, "RenamedAdministrator");
        var otherRow = GetUserRow(html, "OtherUser");
        Assert.DoesNotMatch("<button[^>]*disabled[^>]*>Lock</button>", otherRow);
        Assert.Contains(">Lock</button>", otherRow);
        Assert.DoesNotContain("You cannot lock your own account.", otherRow);
        if (selfLocked)
        {
            Assert.Contains(">Unlock</button>", selfRow);
            Assert.DoesNotMatch("<button[^>]*disabled[^>]*>Unlock</button>", selfRow);
            Assert.True((await fixture.AdminService.UnlockUserAsync("administrator")).Succeeded);
            fixture.Context.ChangeTracker.Clear();
            Assert.Null((await fixture.Context.Users.SingleAsync(user => user.Id == "administrator")).LockoutEnd);
        }
        else
        {
            Assert.Matches("<button[^>]*disabled[^>]*>Lock</button>", selfRow);
            Assert.Contains("You cannot lock your own account.", selfRow);
        }
    }

    private static string GetUserRow(string html, string userName)
    {
        var start = html.IndexOf($"<td>{userName}</td>", StringComparison.Ordinal);
        Assert.True(start >= 0, $"Expected a rendered row for {userName}.");
        var end = html.IndexOf("</tr>", start, StringComparison.Ordinal);
        return html[start..end];
    }

    private static ClaimsPrincipal Administrator() =>
        new(new ClaimsIdentity(
        [
            new Claim(ClaimTypes.NameIdentifier, "administrator"),
            new Claim(ClaimTypes.Role, "Administrator"),
            new Claim(ClaimTypes.Name, "Old administrator name"),
            new Claim("email", "old-admin@example.invalid")
        ], "test"));

    private sealed class AdminTestServices : IPhotoItContextFactory, IAsyncDisposable
    {
        private readonly DbContextOptions<AlbumWebContext> options =
            new DbContextOptionsBuilder<AlbumWebContext>()
                .UseInMemoryDatabase(Guid.NewGuid().ToString())
                .Options;

        public ServiceProvider Services { get; }
        public TestAlbumWebContext Context => (TestAlbumWebContext)Services.GetRequiredService<AlbumWebContext>();
        public AdminService AdminService => Services.GetRequiredService<AdminService>();

        public AdminTestServices(ClaimsPrincipal principal)
        {
            var services = new ServiceCollection();
            services.AddLogging();
            services.AddScoped<AlbumWebContext>(_ => new TestAlbumWebContext(options));
            services.AddIdentityCore<ApplicationUser>()
                .AddUserStore<CosmosIdentityUserStore>();
            services.AddSingleton<IPhotoItContextFactory>(this);
            services.AddSingleton<AlbumCatalog>();
            services.AddSingleton<AuthenticationStateProvider>(new TestAuthenticationStateProvider(principal));
            services.AddScoped<AdminService>();
            Services = services.BuildServiceProvider();
        }

        public DbContext CreateDbContext() => new TestAlbumWebContext(options);

        public async Task SeedAsync(bool selfLocked = false)
        {
            Context.Users.AddRange(
                new ApplicationUser
                {
                    Id = "administrator", UserName = "RenamedAdministrator",
                    Email = "new-admin@example.invalid", EmailConfirmed = true,
                    LockoutEnabled = selfLocked,
                    LockoutEnd = selfLocked ? DateTimeOffset.MaxValue : null
                },
                new ApplicationUser
                {
                    Id = "other-user", UserName = "OtherUser",
                    Email = "other@example.invalid", EmailConfirmed = true
                });
            await Context.SaveChangesAsync();
        }

        public ValueTask DisposeAsync() => Services.DisposeAsync();
    }

    private sealed class TestAuthenticationStateProvider(ClaimsPrincipal principal) : AuthenticationStateProvider
    {
        public override Task<AuthenticationState> GetAuthenticationStateAsync() =>
            Task.FromResult(new AuthenticationState(principal));
    }

    private sealed class AdminHtmlRenderer(IServiceProvider services, ILoggerFactory loggerFactory)
        : StaticHtmlRenderer(services, loggerFactory)
    {
        protected override IComponent ResolveComponentForRenderMode(
            Type componentType,
            int? parentComponentId,
            IComponentActivator componentActivator,
            IComponentRenderMode renderMode) =>
            componentActivator.CreateInstance(componentType);
    }

    private sealed class TestAlbumWebContext(DbContextOptions<AlbumWebContext> options)
        : AlbumWebContext(options)
    {
        public int SaveCount { get; private set; }

        public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
        {
            SaveCount++;
            return base.SaveChangesAsync(cancellationToken);
        }

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);
            modelBuilder.Ignore<IdentityUserPasskey<string>>();
            modelBuilder.Ignore<IdentityPasskeyData>();
        }
    }

    private sealed class TestNavigationManager : NavigationManager
    {
        public TestNavigationManager() => Initialize("https://localhost/", "https://localhost/");
    }
}
