using Microsoft.Extensions.Options;

namespace Renmei.AdminWeb.Configuration;

public sealed class AdminApiOptions
{
    public const string SectionName = "AdminApi";

    public string BaseUrl { get; set; } = "http://localhost:5000";
    public int TimeoutSeconds { get; set; } = 30;
    public int RefreshSkewSeconds { get; set; } = 60;
}

public sealed class AdminApiOptionsValidator : IValidateOptions<AdminApiOptions>
{
    public ValidateOptionsResult Validate(string? name, AdminApiOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var errors = new List<string>();

        if (string.IsNullOrWhiteSpace(options.BaseUrl)
            || !Uri.TryCreate(options.BaseUrl.Trim(), UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            errors.Add("AdminApi:BaseUrl must be a valid absolute http or https URL.");
        }

        if (options.TimeoutSeconds is < 1 or > 300)
        {
            errors.Add("AdminApi:TimeoutSeconds must be between 1 and 300.");
        }

        if (options.RefreshSkewSeconds is < 0 or > 300)
        {
            errors.Add("AdminApi:RefreshSkewSeconds must be between 0 and 300.");
        }

        return errors.Count == 0
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail(errors);
    }
}
