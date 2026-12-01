namespace PhotoIt.Web.VisionEngine;

public sealed class VisionEngineOptions
{
    public const string SectionName = "VisionEngine";

    public string? BaseUrl { get; set; }
    public string? TenantId { get; set; }
    public string? ClientId { get; set; }
    public string? ClientSecret { get; set; }

    /// <summary>Scope for the VisionEngine API, e.g. api://{api-client-id}/.default.</summary>
    public string? Scope { get; set; }

    public int PollIntervalSeconds { get; set; } = 3;
    public int TimeoutSeconds { get; set; } = 300;

    public string? ConfigurationError
    {
        get
        {
            if (string.IsNullOrWhiteSpace(BaseUrl))
                return "AI photo editing is not configured for this environment.";

            if (!Uri.TryCreate(BaseUrl, UriKind.Absolute, out var baseUri) ||
                baseUri.Scheme != Uri.UriSchemeHttps ||
                !string.IsNullOrEmpty(baseUri.UserInfo))
                return "AI photo editing has an invalid API endpoint. Ask an administrator to configure a valid HTTPS VisionEngine URL.";

            if (string.IsNullOrWhiteSpace(Scope))
                return "AI photo editing is not configured for this environment.";

            if (!Scope.TrimEnd('/').EndsWith(".default", StringComparison.OrdinalIgnoreCase))
                return "AI photo editing has an invalid API scope. Ask an administrator to configure the VisionEngine application scope.";

            return null;
        }
    }

    public bool IsConfigured => ConfigurationError is null;
}
