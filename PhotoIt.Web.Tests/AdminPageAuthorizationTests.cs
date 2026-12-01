using System.Reflection;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using PhotoIt.Web.Components.Layout;
using PhotoIt.Web.Components.Pages;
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

    private sealed class TestNavigationManager : NavigationManager
    {
        public TestNavigationManager() => Initialize("https://localhost/", "https://localhost/");
    }
}
