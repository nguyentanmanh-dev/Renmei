using System.Net;
using System.Reflection;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Renmei.AdminWeb.Auth;
using Renmei.AdminWeb.Components;
using Renmei.AdminWeb.Components.Layout;
using Renmei.AdminWeb.Components.Pages;
using Renmei.AdminWeb.Tests.Auth;

namespace Renmei.AdminWeb.Tests.Components;

public sealed class AdminLayoutAndRbacComponentTests
{
    private sealed class TestNavigationManager : NavigationManager
    {
        public List<string> NavigatedUris { get; } = [];

        public TestNavigationManager(string baseUri = "http://localhost:5010/", string currentUri = "http://localhost:5010/")
        {
            Initialize(baseUri, currentUri);
        }

        protected override void NavigateToCore(string uri, NavigationOptions options)
        {
            NavigatedUris.Add(uri);
            Uri = ToAbsoluteUri(uri).ToString();
        }
    }

    private sealed class StubAdminAuthService(AdminAuthSession? activeSession) : IAdminAuthService
    {
        public event Action<AdminAuthSession?>? SessionChanged;

        public Task<AdminLoginResult> LoginAsync(string email, string password, CancellationToken ct = default)
            => Task.FromResult(activeSession is not null
                ? AdminLoginResult.Success(activeSession)
                : AdminLoginResult.Fail(AdminLoginError.InvalidCredentials, "Sai thông tin đăng nhập."));

        public Task<AdminAuthSession?> GetValidSessionAsync(CancellationToken ct = default)
            => Task.FromResult(activeSession);

        public Task<AdminAuthSession?> TryRefreshSessionAsync(CancellationToken ct = default)
            => Task.FromResult(activeSession);

        public Task LogoutAsync(CancellationToken ct = default)
        {
            SessionChanged?.Invoke(null);
            return Task.CompletedTask;
        }
    }

    private static AdminAuthSession CreateSession(params string[] roles)
    {
        var userId = Guid.NewGuid();
        var exp = DateTimeOffset.UtcNow.AddMinutes(15);
        return new AdminAuthSession(
            UserId: userId,
            Email: "staff@renmei.vn",
            DisplayName: "Trần Quản Trị",
            Roles: roles,
            AccessToken: FakeJwtFactory.CreateUnsignedStructuralJwt(userId, exp, roles),
            RefreshToken: "refresh-stub",
            ExpiresAtUtc: exp);
    }

    private static async Task<string> RenderWithRoleAsync<TComponent>(
        AdminAuthSession? session,
        string currentRelativePath = "/",
        IDictionary<string, object?>? parameters = null)
        where TComponent : IComponent
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddCascadingAuthenticationState();
        services.AddRenmeiAdminAuthorization();

        var nav = new TestNavigationManager(
            "http://localhost:5010/",
            $"http://localhost:5010/{currentRelativePath.TrimStart('/')}");
        services.AddSingleton<NavigationManager>(nav);

        var authSvc = new StubAdminAuthService(session);
        services.AddSingleton<IAdminAuthService>(authSvc);
        services.AddScoped<AdminAuthenticationStateProvider>();
        services.AddScoped<AuthenticationStateProvider>(sp =>
            sp.GetRequiredService<AdminAuthenticationStateProvider>());

        await using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        var loggerFactory = scope.ServiceProvider.GetRequiredService<ILoggerFactory>();
        await using var renderer = new HtmlRenderer(scope.ServiceProvider, loggerFactory);

        var paramView = parameters is null
            ? ParameterView.Empty
            : ParameterView.FromDictionary(new Dictionary<string, object?>(parameters));

        return await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var output = await renderer.RenderComponentAsync<TComponent>(paramView);
            return WebUtility.HtmlDecode(output.ToHtmlString());
        });
    }

    [Fact]
    [Trait("Requirement", "FR-011")]
    [Trait("Requirement", "NFR-002")]
    public void Every_routable_page_in_AdminWeb_explicitly_declares_AdminPagePolicy_or_AllowAnonymous()
    {
        var allowedPolicies = new HashSet<string>(StringComparer.Ordinal)
        {
            AdminAuthorizationPolicies.EditorOrAdmin,
            AdminAuthorizationPolicies.AdminOnly
        };

        var routablePages = typeof(AdminWebProgram).Assembly
            .GetTypes()
            .Where(t => t is { IsClass: true, IsAbstract: false }
                        && typeof(IComponent).IsAssignableFrom(t)
                        && t.IsDefined(typeof(RouteAttribute), inherit: false))
            .ToList();

        Assert.NotEmpty(routablePages);

        foreach (var page in routablePages)
        {
            // Không gắn HTTP [Authorize] lên trang InteractiveServer (prerender: false) để tránh lỗi 500 khi F5 deep-link trước khi nạp ProtectedSessionStorage
            Assert.False(
                page.IsDefined(typeof(AuthorizeAttribute), inherit: true),
                $"{page.FullName} must use [AdminPagePolicy] instead of HTTP [Authorize].");

            var allowAnon = page.IsDefined(typeof(AllowAnonymousAttribute), inherit: true);
            var pagePolicy = page.GetCustomAttribute<AdminPagePolicyAttribute>(inherit: true);

            Assert.True(
                allowAnon ^ (pagePolicy is not null),
                $"{page.FullName} must declare either [AllowAnonymous] or [AdminPagePolicy(...)].");

            if (pagePolicy is not null)
            {
                Assert.Contains(pagePolicy.Policy, allowedPolicies);
            }
        }

        // Xác minh cụ thể các trang nhạy cảm bắt buộc khóa chặt bằng AdminOnly
        foreach (var adminOnlyPage in new[]
                 {
                     typeof(UserManagement),
                     typeof(AuditLogViewer),
                     typeof(PlacementQuestionManagement),
                     typeof(AnalyticsDashboard)
                 })
        {
            var policy = adminOnlyPage.GetCustomAttribute<AdminPagePolicyAttribute>(inherit: true);
            Assert.NotNull(policy);
            Assert.Equal(AdminAuthorizationPolicies.AdminOnly, policy.Policy);
        }
    }

    [Fact]
    [Trait("Requirement", "FR-010")]
    [Trait("Requirement", "FR-011")]
    [Trait("Requirement", "FR-013")]
    [Trait("Requirement", "NFR-002")]
    public async Task AdminMainLayout_and_AdminNavMenu_render_role_specific_navigation_and_badges_for_Admin_Editor_and_Anonymous()
    {
        RenderFragment bodyStub = builder => builder.AddContent(0, "BODY_CONTENT");
        var layoutParams = new Dictionary<string, object?> { [nameof(LayoutComponentBase.Body)] = bodyStub };

        // 1. Admin thấy nhãn Admin, nút Đăng xuất và đầy đủ cả 2 nhóm menu (Học liệu + Quản trị Hệ thống)
        var adminHtml = await RenderWithRoleAsync<AdminMainLayout>(
            CreateSession("User", "Admin"),
            parameters: layoutParams);

        Assert.Contains("Trần Quản Trị", adminHtml, StringComparison.Ordinal);
        Assert.Contains("data-testid=\"badge-role-admin\"", adminHtml, StringComparison.Ordinal);
        Assert.Contains("data-testid=\"btn-logout\"", adminHtml, StringComparison.Ordinal);
        Assert.Contains("data-testid=\"nav-kanji\"", adminHtml, StringComparison.Ordinal);
        Assert.Contains("data-testid=\"nav-feedbacks\"", adminHtml, StringComparison.Ordinal);
        Assert.Contains("data-testid=\"nav-users\"", adminHtml, StringComparison.Ordinal);
        Assert.Contains("data-testid=\"nav-audit-logs\"", adminHtml, StringComparison.Ordinal);
        Assert.Contains("data-testid=\"nav-analytics\"", adminHtml, StringComparison.Ordinal);

        // 2. Editor chỉ thấy nhãn Editor và nhóm Học liệu (Kanji, Feedbacks); toàn bộ mục AdminOnly bị ẩn hoàn toàn
        var editorHtml = await RenderWithRoleAsync<AdminMainLayout>(
            CreateSession("User", "Editor"),
            parameters: layoutParams);

        Assert.Contains("data-testid=\"badge-role-editor\"", editorHtml, StringComparison.Ordinal);
        Assert.Contains("data-testid=\"nav-dashboard\"", editorHtml, StringComparison.Ordinal);
        Assert.Contains("data-testid=\"nav-kanji\"", editorHtml, StringComparison.Ordinal);
        Assert.Contains("data-testid=\"nav-feedbacks\"", editorHtml, StringComparison.Ordinal);
        Assert.DoesNotContain("data-testid=\"nav-users\"", editorHtml, StringComparison.Ordinal);
        Assert.DoesNotContain("data-testid=\"nav-placement\"", editorHtml, StringComparison.Ordinal);
        Assert.DoesNotContain("data-testid=\"nav-audit-logs\"", editorHtml, StringComparison.Ordinal);
        Assert.DoesNotContain("data-testid=\"nav-analytics\"", editorHtml, StringComparison.Ordinal);

        // 3. Chưa đăng nhập (Anonymous): ẩn toàn bộ liên kết quản trị và hiện nút Đăng nhập
        var anonHtml = await RenderWithRoleAsync<AdminMainLayout>(
            session: null,
            parameters: layoutParams);

        Assert.Contains("data-testid=\"topbar-login-link\"", anonHtml, StringComparison.Ordinal);
        Assert.DoesNotContain("data-testid=\"nav-kanji\"", anonHtml, StringComparison.Ordinal);
        Assert.DoesNotContain("data-testid=\"nav-users\"", anonHtml, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Requirement", "FR-010")]
    [Trait("Requirement", "FR-011")]
    [Trait("Requirement", "FR-013")]
    [Trait("Requirement", "NFR-002")]
    public async Task RoleGuarded_pages_enforce_EditorOrAdmin_and_AdminOnly_policies_accurately()
    {
        var editorSession = CreateSession("Editor");
        var adminSession = CreateSession("Admin");
        var learnerOnlySession = CreateSession("User");

        // 1. Anonymous truy cập /kanji -> bị chuyển hướng tới /login?returnUrl=%2Fkanji
        var anonKanjiHtml = await RenderWithRoleAsync<KanjiManagement>(session: null, currentRelativePath: "/kanji");
        Assert.Contains("data-testid=\"redirect-to-login\"", anonKanjiHtml, StringComparison.Ordinal);
        Assert.Contains("/login?returnUrl=%2Fkanji", anonKanjiHtml, StringComparison.Ordinal);
        Assert.DoesNotContain("data-testid=\"page-kanji-management\"", anonKanjiHtml, StringComparison.Ordinal);

        // 2. Tài khoản học viên chỉ có role User bị chặn 403 trên cả trang EditorOrAdmin lẫn AdminOnly
        var learnerKanjiHtml = await RenderWithRoleAsync<KanjiManagement>(learnerOnlySession, "/kanji");
        Assert.Contains("data-testid=\"access-denied\"", learnerKanjiHtml, StringComparison.Ordinal);
        Assert.DoesNotContain("data-testid=\"page-kanji-management\"", learnerKanjiHtml, StringComparison.Ordinal);

        // 3. Editor vào được /kanji và Dashboard (chỉ thấy thẻ Kanji/Feedback), nhưng bị chặn 403 khi mở trực tiếp /users hoặc /audit-logs
        var editorKanjiHtml = await RenderWithRoleAsync<KanjiManagement>(editorSession, "/kanji");
        Assert.Contains("data-testid=\"page-kanji-management\"", editorKanjiHtml, StringComparison.Ordinal);

        var editorDashboardHtml = await RenderWithRoleAsync<Dashboard>(editorSession, "/");
        Assert.Contains("data-testid=\"card-kanji\"", editorDashboardHtml, StringComparison.Ordinal);
        Assert.DoesNotContain("data-testid=\"card-users\"", editorDashboardHtml, StringComparison.Ordinal);
        Assert.DoesNotContain("data-testid=\"card-audit-logs\"", editorDashboardHtml, StringComparison.Ordinal);

        var editorUsersHtml = await RenderWithRoleAsync<UserManagement>(editorSession, "/users");
        Assert.Contains("data-testid=\"access-denied\"", editorUsersHtml, StringComparison.Ordinal);
        Assert.Contains("AdminOnly", editorUsersHtml, StringComparison.Ordinal);
        Assert.DoesNotContain("data-testid=\"page-user-management\"", editorUsersHtml, StringComparison.Ordinal);

        var editorAuditHtml = await RenderWithRoleAsync<AuditLogViewer>(editorSession, "/audit-logs");
        Assert.Contains("data-testid=\"access-denied\"", editorAuditHtml, StringComparison.Ordinal);
        Assert.DoesNotContain("data-testid=\"page-audit-logs\"", editorAuditHtml, StringComparison.Ordinal);

        // 4. Admin truy cập được đầy đủ /users, /audit-logs và toàn bộ thẻ trên Dashboard
        var adminUsersHtml = await RenderWithRoleAsync<UserManagement>(adminSession, "/users");
        Assert.Contains("data-testid=\"page-user-management\"", adminUsersHtml, StringComparison.Ordinal);

        var adminAuditHtml = await RenderWithRoleAsync<AuditLogViewer>(adminSession, "/audit-logs");
        Assert.Contains("data-testid=\"page-audit-logs\"", adminAuditHtml, StringComparison.Ordinal);

        var adminDashboardHtml = await RenderWithRoleAsync<Dashboard>(adminSession, "/");
        Assert.Contains("data-testid=\"card-kanji\"", adminDashboardHtml, StringComparison.Ordinal);
        Assert.Contains("data-testid=\"card-users\"", adminDashboardHtml, StringComparison.Ordinal);
        Assert.Contains("data-testid=\"card-audit-logs\"", adminDashboardHtml, StringComparison.Ordinal);

        // 5. Trang Login hiển thị biểu mẫu đăng nhập JWT cho người dùng chưa xác thực
        var loginHtml = await RenderWithRoleAsync<Login>(session: null, currentRelativePath: "/login");
        Assert.Contains("data-testid=\"btn-submit-login\"", loginHtml, StringComparison.Ordinal);
        Assert.Contains("admin-email", loginHtml, StringComparison.Ordinal);
        Assert.Contains("admin-password", loginHtml, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Requirement", "FR-001")]
    [Trait("Requirement", "NFR-002")]
    public async Task AdminWeb_host_serves_health_static_css_login_and_deep_linked_routes_over_HTTP()
    {
        var webRoot = ResolveAdminWebProjectDirectory();
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            EnvironmentName = "Production",
            ContentRootPath = webRoot,
            WebRootPath = Path.Combine(webRoot, "wwwroot")
        });
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["AdminApi:BaseUrl"] = "http://localhost:5000",
            ["AdminApi:TimeoutSeconds"] = "15",
            ["AdminApi:RefreshSkewSeconds"] = "60"
        });

        builder.Services.AddRazorComponents().AddInteractiveServerComponents();
        builder.Services.AddHealthChecks();
        builder.Services.AddRenmeiAdminWeb(builder.Configuration);

        await using var app = builder.Build();
        app.UseStaticFiles();
        app.UseAntiforgery();
        app.MapHealthChecks("/health");
        app.MapRazorComponents<App>().AddInteractiveServerRenderMode();

        await app.StartAsync();
        try
        {
            using var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };

            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health")).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/app.css")).StatusCode);

            foreach (var route in new[] { "/login", "/", "/kanji", "/users", "/audit-logs" })
            {
                using var resp = await client.GetAsync(route);
                Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
                var html = await resp.Content.ReadAsStringAsync();
                Assert.Contains("Renmei Admin Portal", html, StringComparison.Ordinal);
                Assert.Contains("_framework/blazor.web.js", html, StringComparison.Ordinal);
            }
        }
        finally
        {
            await app.StopAsync();
        }
    }

    private static string ResolveAdminWebProjectDirectory()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Renmei.Backend.slnx")))
        {
            dir = dir.Parent;
        }

        Assert.NotNull(dir);
        return Path.Combine(dir.FullName, "src", "Renmei.AdminWeb");
    }
}
