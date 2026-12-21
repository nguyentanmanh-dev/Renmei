using Microsoft.AspNetCore.Authorization;

namespace Renmei.AdminWeb.Auth;

public static class AdminAuthorizationPolicies
{
    public const string RoleUser = "User";
    public const string RoleEditor = "Editor";
    public const string RoleAdmin = "Admin";

    public const string EditorOrAdmin = "EditorOrAdmin";
    public const string AdminOnly = "AdminOnly";

    public static IServiceCollection AddRenmeiAdminAuthorization(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddAuthorizationCore(options =>
        {
            var editorOrAdminPolicy = new AuthorizationPolicyBuilder()
                .RequireAuthenticatedUser()
                .RequireRole(RoleEditor, RoleAdmin)
                .Build();

            var adminOnlyPolicy = new AuthorizationPolicyBuilder()
                .RequireAuthenticatedUser()
                .RequireRole(RoleAdmin)
                .Build();

            options.DefaultPolicy = editorOrAdminPolicy;
            options.AddPolicy(EditorOrAdmin, editorOrAdminPolicy);
            options.AddPolicy(AdminOnly, adminOnlyPolicy);
        });

        return services;
    }

    public static bool HasPortalAccess(IEnumerable<string>? roles)
        => roles is not null
           && roles.Any(r =>
               string.Equals(r, RoleEditor, StringComparison.Ordinal)
               || string.Equals(r, RoleAdmin, StringComparison.Ordinal));

    public static bool IsAdmin(IEnumerable<string>? roles)
        => roles is not null
           && roles.Any(r => string.Equals(r, RoleAdmin, StringComparison.Ordinal));
}
