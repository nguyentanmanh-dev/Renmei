using System.Reflection;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Primitives;
using Renmei.Domain.Users;
using Renmei.WebApi.Common;
using Renmei.WebApi.Controllers;

namespace Renmei.Architecture.Tests;

public sealed class EndpointSecurityTests
{
    private static IReadOnlyList<Type> GetAllApiControllers()
        => typeof(Program).Assembly
            .GetTypes()
            .Where(t => t is { IsAbstract: false, IsClass: true } && typeof(ControllerBase).IsAssignableFrom(t))
            .ToList();

    [Fact]
    public void All_api_controllers_use_api_v1_route_prefix()
    {
        var controllers = GetAllApiControllers();
        Assert.NotEmpty(controllers);

        foreach (var controller in controllers)
        {
            var route = controller.GetCustomAttributes(typeof(RouteAttribute), inherit: false)
                .Cast<RouteAttribute>()
                .SingleOrDefault();

            Assert.NotNull(route);
            Assert.StartsWith("api/v1/", route.Template, StringComparison.Ordinal);
        }
    }

    [Fact]
    [Trait("Requirement", "NFR-002")]
    public void KanjiController_requires_authentication()
    {
        var authorize = typeof(KanjiController)
            .GetCustomAttributes(typeof(AuthorizeAttribute), inherit: true)
            .Cast<AuthorizeAttribute>()
            .SingleOrDefault();

        Assert.NotNull(authorize);
        Assert.False(typeof(KanjiController).IsDefined(typeof(AllowAnonymousAttribute), inherit: true));
    }

    [Fact]
    [Trait("Requirement", "FR-001")]
    public void MeController_requires_authentication()
    {
        var authorize = typeof(MeController)
            .GetCustomAttributes(typeof(AuthorizeAttribute), inherit: true)
            .Cast<AuthorizeAttribute>()
            .SingleOrDefault();

        Assert.NotNull(authorize);
        Assert.False(typeof(MeController).IsDefined(typeof(AllowAnonymousAttribute), inherit: true));
    }

    [Fact]
    [Trait("Requirement", "FR-003")]
    [Trait("Requirement", "NFR-002")]
    public void ReviewController_requires_authentication_without_AllowAnonymous()
    {
        var authorize = typeof(ReviewController)
            .GetCustomAttributes(typeof(AuthorizeAttribute), inherit: true)
            .Cast<AuthorizeAttribute>()
            .SingleOrDefault();

        Assert.NotNull(authorize);
        Assert.Null(authorize.Policy);
        Assert.False(typeof(ReviewController).IsDefined(typeof(AllowAnonymousAttribute), inherit: true));

        var actions = typeof(ReviewController)
            .GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly);
        Assert.NotEmpty(actions);
        Assert.All(actions, action =>
            Assert.False(action.IsDefined(typeof(AllowAnonymousAttribute), inherit: true)));
    }

    [Fact]
    [Trait("Requirement", "FR-004")]
    [Trait("Requirement", "NFR-002")]
    public void LearningController_requires_authentication_without_AllowAnonymous()
    {
        var authorize = typeof(LearningController)
            .GetCustomAttributes(typeof(AuthorizeAttribute), inherit: true)
            .Cast<AuthorizeAttribute>()
            .SingleOrDefault();

        Assert.NotNull(authorize);
        Assert.Null(authorize.Policy);
        Assert.False(typeof(LearningController).IsDefined(typeof(AllowAnonymousAttribute), inherit: true));

        var actions = typeof(LearningController)
            .GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly);
        Assert.NotEmpty(actions);
        Assert.All(actions, action =>
            Assert.False(action.IsDefined(typeof(AllowAnonymousAttribute), inherit: true)));
    }

    [Fact]
    [Trait("Requirement", "FR-004")]
    [Trait("Requirement", "NFR-002")]
    public void QueueController_requires_authentication_without_AllowAnonymous()
    {
        var authorize = typeof(QueueController)
            .GetCustomAttributes(typeof(AuthorizeAttribute), inherit: true)
            .Cast<AuthorizeAttribute>()
            .SingleOrDefault();

        Assert.NotNull(authorize);
        Assert.Null(authorize.Policy);
        Assert.False(typeof(QueueController).IsDefined(typeof(AllowAnonymousAttribute), inherit: true));

        var actions = typeof(QueueController)
            .GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly);
        Assert.NotEmpty(actions);
        Assert.All(actions, action =>
            Assert.False(action.IsDefined(typeof(AllowAnonymousAttribute), inherit: true)));
    }

    [Fact]
    [Trait("Requirement", "FR-002")]
    [Trait("Requirement", "NFR-002")]
    public void PlacementController_requires_authentication_without_AllowAnonymous()
    {
        var authorize = typeof(PlacementController)
            .GetCustomAttributes(typeof(AuthorizeAttribute), inherit: true)
            .Cast<AuthorizeAttribute>()
            .SingleOrDefault();

        Assert.NotNull(authorize);
        Assert.Null(authorize.Policy);
        Assert.False(typeof(PlacementController).IsDefined(typeof(AllowAnonymousAttribute), inherit: true));

        var actions = typeof(PlacementController)
            .GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly);
        Assert.NotEmpty(actions);
        Assert.All(actions, action =>
            Assert.False(action.IsDefined(typeof(AllowAnonymousAttribute), inherit: true)));
    }

    [Fact]
    [Trait("Requirement", "FR-004")]
    [Trait("Requirement", "FR-006")]
    [Trait("Requirement", "NFR-002")]
    public void StatsController_and_StreakController_require_authentication_without_AllowAnonymous()
    {
        foreach (var controllerType in new[] { typeof(StatsController), typeof(StreakController) })
        {
            var authorize = controllerType
                .GetCustomAttributes(typeof(AuthorizeAttribute), inherit: true)
                .Cast<AuthorizeAttribute>()
                .SingleOrDefault();

            Assert.NotNull(authorize);
            Assert.Null(authorize.Policy);
            Assert.False(controllerType.IsDefined(typeof(AllowAnonymousAttribute), inherit: true));

            var actions = controllerType
                .GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly);
            Assert.NotEmpty(actions);
            Assert.All(actions, action =>
                Assert.False(action.IsDefined(typeof(AllowAnonymousAttribute), inherit: true)));
        }
    }

    [Fact]
    [Trait("Requirement", "NFR-002")]
    public void AdminKanjiController_requires_EditorOrAdmin_policy_and_has_no_dev_only_filter()
    {
        var authorize = typeof(AdminKanjiController)
            .GetCustomAttributes(typeof(AuthorizeAttribute), inherit: true)
            .Cast<AuthorizeAttribute>()
            .SingleOrDefault();

        Assert.NotNull(authorize);
        Assert.Equal(AuthorizationPolicies.EditorOrAdmin, authorize.Policy);
        Assert.DoesNotContain(
            typeof(AdminKanjiController).GetCustomAttributes(inherit: true),
            attr => attr.GetType().Name.Contains("DevelopmentOnly", StringComparison.Ordinal));
    }

    [Fact]
    [Trait("Requirement", "FR-011")]
    [Trait("Requirement", "NFR-002")]
    public void AdminUserController_requires_AdminOnly_policy()
    {
        var authorize = typeof(AdminUserController)
            .GetCustomAttributes(typeof(AuthorizeAttribute), inherit: true)
            .Cast<AuthorizeAttribute>()
            .SingleOrDefault();

        Assert.NotNull(authorize);
        Assert.Equal(AuthorizationPolicies.AdminOnly, authorize.Policy);
    }

    [Fact]
    [Trait("Requirement", "FR-013")]
    [Trait("Requirement", "NFR-004")]
    public void AdminAuditLogController_requires_AdminOnly_policy_and_exposes_no_mutation_endpoints()
    {
        var authorize = typeof(AdminAuditLogController)
            .GetCustomAttributes(typeof(AuthorizeAttribute), inherit: true)
            .Cast<AuthorizeAttribute>()
            .SingleOrDefault();

        Assert.NotNull(authorize);
        Assert.Equal(AuthorizationPolicies.AdminOnly, authorize.Policy);

        var actions = typeof(AdminAuditLogController)
            .GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly);

        Assert.NotEmpty(actions);
        foreach (var action in actions)
        {
            Assert.True(action.IsDefined(typeof(HttpGetAttribute), inherit: true));
            Assert.False(action.IsDefined(typeof(HttpPostAttribute), inherit: true));
            Assert.False(action.IsDefined(typeof(HttpPutAttribute), inherit: true));
            Assert.False(action.IsDefined(typeof(HttpPatchAttribute), inherit: true));
            Assert.False(action.IsDefined(typeof(HttpDeleteAttribute), inherit: true));
        }
    }

    [Fact]
    [Trait("Requirement", "FR-013")]
    [Trait("Requirement", "NFR-004")]
    public void No_controller_across_assembly_or_OpenAPI_spec_defines_PUT_PATCH_DELETE_or_POST_on_AuditLogs()
    {
        // 1. Quét toàn bộ Controller trong WebApi assembly (không chỉ AdminAuditLogController) để chắc chắn không có bất kỳ route audit-log ẩn nào nhận PUT/PATCH/DELETE/POST
        var matchedAuditActions = 0;
        foreach (var controller in GetAllApiControllers())
        {
            var controllerRoute = controller.GetCustomAttribute<RouteAttribute>()?.Template ?? string.Empty;
            var actions = controller.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly);

            foreach (var action in actions)
            {
                var methodAttrs = action.GetCustomAttributes<HttpMethodAttribute>(inherit: true).ToList();
                var actionTemplates = methodAttrs.Count == 0
                    ? [string.Empty]
                    : methodAttrs.Select(a => a.Template ?? string.Empty).ToList();

                var touchesAuditLogs = controllerRoute.Contains("audit-log", StringComparison.OrdinalIgnoreCase)
                                       || actionTemplates.Any(t => t.Contains("audit-log", StringComparison.OrdinalIgnoreCase));

                if (!touchesAuditLogs)
                {
                    continue;
                }

                matchedAuditActions++;
                Assert.NotEmpty(methodAttrs);

                var verbs = methodAttrs
                    .SelectMany(a => a.HttpMethods)
                    .Select(v => v.ToUpperInvariant())
                    .Distinct()
                    .ToList();

                Assert.Equal(["GET"], verbs);
                Assert.DoesNotContain("PUT", verbs);
                Assert.DoesNotContain("PATCH", verbs);
                Assert.DoesNotContain("DELETE", verbs);
                Assert.DoesNotContain("POST", verbs);
            }
        }

        Assert.Equal(1, matchedAuditActions);

        // 2. Đối chiếu đặc tả OpenAPI (admin.yaml & learner.yaml): chỉ có duy nhất `GET /audit-logs` trên admin.yaml, không có PUT/PATCH/DELETE/POST hay `/audit-logs/{id}`
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Renmei.Backend.slnx")))
        {
            dir = dir.Parent;
        }

        Assert.NotNull(dir);
        var adminYaml = File.ReadAllText(Path.Combine(dir.FullName, "docs", "02-design", "openapi", "admin.yaml"));
        var learnerYaml = File.ReadAllText(Path.Combine(dir.FullName, "docs", "02-design", "openapi", "learner.yaml"));

        Assert.DoesNotContain("audit-log", learnerYaml, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("/audit-logs/{", adminYaml, StringComparison.OrdinalIgnoreCase);

        var auditPathBlock = Regex.Match(
            adminYaml,
            @"^\s{2}/audit-logs:\r?\n(?<body>(?:\s{4,}.*\r?\n|\s*\r?\n)*)",
            RegexOptions.Multiline);
        Assert.True(auditPathBlock.Success, "Không tìm thấy định nghĩa đường dẫn `/audit-logs:` trong docs/02-design/openapi/admin.yaml.");

        var declaredVerbs = Regex.Matches(auditPathBlock.Groups["body"].Value, @"^\s{4}(?<verb>get|post|put|patch|delete|options|head):", RegexOptions.Multiline)
            .Select(m => m.Groups["verb"].Value)
            .ToList();

        Assert.Equal(["get"], declaredVerbs);
    }

    [Fact]
    [Trait("Requirement", "NFR-002")]
    public void All_admin_controllers_enforce_EditorOrAdmin_or_AdminOnly_policy_without_AllowAnonymous()
    {
        var allowedPolicies = new HashSet<string>(StringComparer.Ordinal)
        {
            AuthorizationPolicies.EditorOrAdmin,
            AuthorizationPolicies.AdminOnly
        };

        var adminControllers = GetAllApiControllers()
            .Where(c =>
            {
                var route = c.GetCustomAttribute<RouteAttribute>();
                return route is not null && route.Template.StartsWith("api/v1/admin", StringComparison.Ordinal);
            })
            .ToList();

        Assert.NotEmpty(adminControllers);

        foreach (var controller in adminControllers)
        {
            var authorize = controller.GetCustomAttribute<AuthorizeAttribute>(inherit: true);
            Assert.NotNull(authorize);
            Assert.NotNull(authorize.Policy);
            Assert.Contains(authorize.Policy, allowedPolicies);
            Assert.False(controller.IsDefined(typeof(AllowAnonymousAttribute), inherit: true));

            var publicActions = controller.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly);
            Assert.All(publicActions, action =>
                Assert.False(action.IsDefined(typeof(AllowAnonymousAttribute), inherit: true)));
        }
    }

    [Fact]
    [Trait("Requirement", "NFR-002")]
    public async Task AddRenmeiAuthorization_registers_EditorOrAdmin_and_AdminOnly_policies_with_expected_roles()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddRenmeiAuthorization();

        await using var provider = services.BuildServiceProvider();
        var policyProvider = provider.GetRequiredService<IAuthorizationPolicyProvider>();

        var editorOrAdmin = await policyProvider.GetPolicyAsync(AuthorizationPolicies.EditorOrAdmin);
        Assert.NotNull(editorOrAdmin);
        var editorOrAdminRoles = Assert.Single(editorOrAdmin.Requirements.OfType<RolesAuthorizationRequirement>());
        Assert.Equal([RoleNames.Editor, RoleNames.Admin], editorOrAdminRoles.AllowedRoles);

        var adminOnly = await policyProvider.GetPolicyAsync(AuthorizationPolicies.AdminOnly);
        Assert.NotNull(adminOnly);
        var adminOnlyRoles = Assert.Single(adminOnly.Requirements.OfType<RolesAuthorizationRequirement>());
        Assert.Equal([RoleNames.Admin], adminOnlyRoles.AllowedRoles);
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("*", false)]
    [InlineData("W/\"AQID\"", false)]
    [InlineData("AQID", false)]
    [InlineData("\"not-base64!\"", false)]
    [InlineData("\"\"", false)]
    [InlineData("\"AQIDBAUGBwg=\"", true)]
    public void ETagHelper_TryParseIfMatch_validates_strong_etags(string? raw, bool expected)
    {
        var values = raw is null ? StringValues.Empty : new StringValues(raw);
        var ok = ETagHelper.TryParseIfMatch(values, out var bytes);

        Assert.Equal(expected, ok);
        if (expected)
        {
            Assert.Equal(8, bytes.Length);
        }
    }

    [Fact]
    public void ETagHelper_TryParseIfMatch_rejects_multiple_header_values()
    {
        var values = new StringValues(["\"AQIDBAUGBwg=\"", "\"CAcGBQQDAgE=\""]);
        Assert.False(ETagHelper.TryParseIfMatch(values, out _));
    }
}
