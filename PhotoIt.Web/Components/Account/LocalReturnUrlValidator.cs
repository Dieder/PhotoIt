namespace PhotoIt.Web.Components.Account;

public static class LocalReturnUrlValidator
{
    public static string Normalize(string? value) => IsLocal(value) ? value! : "/";

    public static bool IsLocal(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Contains('\\'))
            return false;

        return value.StartsWith("~/", StringComparison.Ordinal)
            || (value.StartsWith("/", StringComparison.Ordinal)
                && !value.StartsWith("//", StringComparison.Ordinal)
                && !value.StartsWith("/\\", StringComparison.Ordinal));
    }
}
