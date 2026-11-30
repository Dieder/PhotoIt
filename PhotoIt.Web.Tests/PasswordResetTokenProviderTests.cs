using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using PhotoIt.Web.Data;
using PhotoIt.Web.Identity;
using Xunit;

namespace PhotoIt.Web.Tests;

public class PasswordResetTokenProviderTests
{
    [Fact]
    public void Registration_ScopesOneHourLifetimeToPasswordResetTokens()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddIdentityCore<ApplicationUser>()
            .AddDefaultTokenProviders()
            .AddPhotoItPasswordResetTokenProvider();

        using var provider = services.BuildServiceProvider();
        var tokenOptions = provider.GetRequiredService<IOptions<IdentityOptions>>().Value.Tokens;
        var resetOptions = provider.GetRequiredService<IOptions<PasswordResetTokenProviderOptions>>().Value;
        var defaultOptions = provider.GetRequiredService<IOptions<DataProtectionTokenProviderOptions>>().Value;

        Assert.Equal(PasswordResetTokenProvider.ProviderName, tokenOptions.PasswordResetTokenProvider);
        Assert.Equal("Default", tokenOptions.EmailConfirmationTokenProvider);
        Assert.Equal("PhotoItPasswordResetTokenProvider", resetOptions.Name);
        Assert.Equal(TimeSpan.FromHours(1), resetOptions.TokenLifespan);
        Assert.Equal(TimeSpan.FromDays(1), defaultOptions.TokenLifespan);
    }

    [Fact]
    public void Registration_RequiresConfiguredPasswordComplexity()
    {
        var services = new ServiceCollection();
        services.AddIdentityCore<ApplicationUser>(ApplicationIdentityOptions.Configure);

        using var provider = services.BuildServiceProvider();
        var passwordOptions = provider.GetRequiredService<IOptions<IdentityOptions>>().Value.Password;

        Assert.Equal(8, passwordOptions.RequiredLength);
        Assert.True(passwordOptions.RequireUppercase);
        Assert.True(passwordOptions.RequireLowercase);
        Assert.True(passwordOptions.RequireDigit);
        Assert.True(passwordOptions.RequireNonAlphanumeric);
    }
}
