using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.Options;
using Renmei.AdminWeb.Auth;
using Renmei.AdminWeb.Configuration;
using Renmei.AdminWeb.Kanji;
using Renmei.AdminWeb.Users;

namespace Renmei.AdminWeb;

public static class DependencyInjection
{
    public static IServiceCollection AddRenmeiAdminWeb(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.AddSingleton<IValidateOptions<AdminApiOptions>, AdminApiOptionsValidator>();
        services.AddOptions<AdminApiOptions>()
            .Bind(configuration.GetSection(AdminApiOptions.SectionName))
            .ValidateOnStart();

        services.AddSingleton(TimeProvider.System);
        services.AddCascadingAuthenticationState();
        services.AddRenmeiAdminAuthorization();

        services.AddScoped<IAdminSessionStorage, ProtectedBrowserAdminSessionStorage>();
        services.AddScoped<IAdminAuthService, AdminAuthService>();
        services.AddScoped<IAdminUsersClient, AdminUsersClient>();
        services.AddScoped<AdminUserManagementState>();
        services.AddScoped<IAdminKanjiClient, AdminKanjiClient>();
        services.AddScoped<AdminKanjiManagementState>();
        services.AddScoped<AdminAuthenticationStateProvider>();
        services.AddScoped<AuthenticationStateProvider>(sp =>
            sp.GetRequiredService<AdminAuthenticationStateProvider>());
        services.AddTransient<AdminBearerTokenHandler>();

        services.AddHttpClient(AdminAuthService.AuthHttpClientName, ConfigureApiBaseClient);
        services.AddHttpClient(AdminBearerTokenHandler.AuthenticatedHttpClientName, ConfigureApiBaseClient)
            .AddHttpMessageHandler<AdminBearerTokenHandler>();

        return services;
    }

    private static void ConfigureApiBaseClient(IServiceProvider sp, HttpClient client)
    {
        var opts = sp.GetRequiredService<IOptions<AdminApiOptions>>().Value;
        var normalizedBaseUrl = opts.BaseUrl.Trim().TrimEnd('/') + "/";
        client.BaseAddress = new Uri(normalizedBaseUrl, UriKind.Absolute);
        client.Timeout = TimeSpan.FromSeconds(opts.TimeoutSeconds);
    }
}
