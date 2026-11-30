using System.Reflection;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components;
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
}
