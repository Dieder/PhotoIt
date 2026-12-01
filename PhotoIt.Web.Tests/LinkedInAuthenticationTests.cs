using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using PhotoIt.Web.Authentication;
using Xunit;

namespace PhotoIt.Web.Tests;

public class LinkedInAuthenticationTests
{
    [Fact]
    public async Task AddLinkedInOpenIdConnect_RegistersConfiguredOidcProvider()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["LinkedIn:ClientId"] = "public-client-id",
                ["LinkedIn:ClientSecret"] = "test-secret"
            })
            .Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAuthentication()
            .AddLinkedInOpenIdConnect(configuration);

        using var provider = services.BuildServiceProvider();
        var schemes = await provider.GetRequiredService<IAuthenticationSchemeProvider>().GetAllSchemesAsync();
        var scheme = Assert.Single(schemes, scheme => scheme.Name == LinkedInAuthenticationExtensions.Scheme);
        Assert.Equal(typeof(OpenIdConnectHandler), scheme.HandlerType);

        var options = provider.GetRequiredService<IOptionsMonitor<OpenIdConnectOptions>>()
            .Get(LinkedInAuthenticationExtensions.Scheme);
        Assert.Equal("https://www.linkedin.com/oauth", options.Authority);
        Assert.Equal("https://www.linkedin.com/oauth/.well-known/openid-configuration", options.MetadataAddress);
        Assert.Equal("public-client-id", options.ClientId);
        Assert.Equal("test-secret", options.ClientSecret);
        Assert.Equal(IdentityConstants.ExternalScheme, options.SignInScheme);
        Assert.Equal("/signin-linkedin", options.CallbackPath);
        Assert.Equal("code", options.ResponseType);
        Assert.Equal(["openid", "profile", "email"], options.Scope);
        Assert.True(options.GetClaimsFromUserInfoEndpoint);
    }

    [Theory]
    [InlineData(null, "test-secret")]
    [InlineData("client-id", null)]
    [InlineData(" ", "test-secret")]
    [InlineData("client-id", " ")]
    public async Task AddLinkedInOpenIdConnect_DoesNotRegisterWithoutBothCredentials(
        string? clientId,
        string? clientSecret)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["LinkedIn:ClientId"] = clientId,
                ["LinkedIn:ClientSecret"] = clientSecret
            })
            .Build();
        var services = new ServiceCollection();
        services.AddAuthentication()
            .AddLinkedInOpenIdConnect(configuration);

        using var provider = services.BuildServiceProvider();
        var schemes = await provider.GetRequiredService<IAuthenticationSchemeProvider>().GetAllSchemesAsync();

        Assert.DoesNotContain(schemes, scheme => scheme.Name == LinkedInAuthenticationExtensions.Scheme);
    }
}
