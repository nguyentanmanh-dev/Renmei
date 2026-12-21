namespace Renmei.AdminWeb.Auth;

public static class ReturnUrlValidator
{
    public static string NormalizeSafeReturnUrl(string? returnUrl)
    {
        if (string.IsNullOrWhiteSpace(returnUrl))
        {
            return "/";
        }

        var trimmed = returnUrl.Trim();
        if (!trimmed.StartsWith('/')
            || trimmed.StartsWith("//", StringComparison.Ordinal)
            || trimmed.StartsWith("/\\", StringComparison.Ordinal)
            || trimmed.Any(char.IsControl))
        {
            return "/";
        }

        if (!Uri.TryCreate(trimmed, UriKind.Relative, out _))
        {
            return "/";
        }

        if (trimmed.StartsWith("/login", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("/logout", StringComparison.OrdinalIgnoreCase))
        {
            return "/";
        }

        return trimmed;
    }
}
