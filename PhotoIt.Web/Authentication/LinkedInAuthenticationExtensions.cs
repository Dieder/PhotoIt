using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Identity;

namespace PhotoIt.Web.Authentication;

public static class LinkedInAuthenticationExtensions
{
    public const string Scheme = "LinkedIn";
    public const string CallbackPath = "/signin-linkedin";
    public const string Authority = "https://www.linkedin.com/oauth";
    public const string MetadataAddress = "https://www.linkedin.com/oauth/.well-known/openid-configuration";

    public static AuthenticationBuilder AddLinkedInOpenIdConnect(
        this AuthenticationBuilder builder,
        IConfiguration configuration)
    {
        var clientId = configuration["LinkedIn:ClientId"];
        var clientSecret = configuration["LinkedIn:ClientSecret"];
        if (string.IsNullOrWhiteSpace(clientId) || string.IsNullOrWhiteSpace(clientSecret))
            return builder;

        return builder.AddOpenIdConnect(Scheme, "LinkedIn", options =>
        {
            options.Authority = Authority;
            options.MetadataAddress = MetadataAddress;
            options.ClientId = clientId;
            options.ClientSecret = clientSecret;
            options.SignInScheme = IdentityConstants.ExternalScheme;
            options.CallbackPath = CallbackPath;
            options.ResponseType = "code";
            options.Scope.Clear();
            options.Scope.Add("openid");
            options.Scope.Add("profile");
            options.Scope.Add("email");
            options.GetClaimsFromUserInfoEndpoint = true;
        });
    }
}
