using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;
using PhotoIt.Web.Data;

namespace PhotoIt.Web.Identity;

public sealed class PasswordResetTokenProviderOptions : DataProtectionTokenProviderOptions
{
}

public sealed class PasswordResetTokenProvider : DataProtectorTokenProvider<ApplicationUser>
{
    public const string ProviderName = "PhotoItPasswordReset";

    public PasswordResetTokenProvider(
        IDataProtectionProvider dataProtectionProvider,
        IOptions<PasswordResetTokenProviderOptions> options,
        ILogger<DataProtectorTokenProvider<ApplicationUser>> logger)
        : base(
            dataProtectionProvider,
            Microsoft.Extensions.Options.Options.Create<DataProtectionTokenProviderOptions>(options.Value),
            logger)
    {
    }
}

public static class PasswordResetTokenProviderIdentityBuilderExtensions
{
    public static IdentityBuilder AddPhotoItPasswordResetTokenProvider(this IdentityBuilder builder)
    {
        builder.Services.Configure<IdentityOptions>(options =>
            options.Tokens.PasswordResetTokenProvider = PasswordResetTokenProvider.ProviderName);
        builder.Services.Configure<PasswordResetTokenProviderOptions>(options =>
        {
            options.Name = "PhotoItPasswordResetTokenProvider";
            options.TokenLifespan = TimeSpan.FromHours(1);
        });

        return builder.AddTokenProvider<PasswordResetTokenProvider>(PasswordResetTokenProvider.ProviderName);
    }
}
