using System.Net;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Renmei.AdminWeb.Auth;
using Renmei.AdminWeb.Components.Pages;
using Renmei.AdminWeb.Components.Shared;
using Renmei.AdminWeb.Kanji;
using Renmei.AdminWeb.Tests.Auth;

namespace Renmei.AdminWeb.Tests.Components;

public sealed class KanjiManagementComponentTests
{
    private sealed class StubNavigationManager : NavigationManager
    {
        public StubNavigationManager(string currentUri = "http://localhost:5010/kanji")
        {
            Initialize("http://localhost:5010/", currentUri);
        }

        protected override void NavigateToCore(string uri, NavigationOptions options)
        {
            Uri = ToAbsoluteUri(uri).ToString();
        }
    }

    private sealed class StubAdminAuthService(AdminAuthSession? session) : IAdminAuthService
    {
        public event Action<AdminAuthSession?>? SessionChanged;

        public Task<AdminLoginResult> LoginAsync(string email, string password, CancellationToken ct = default)
            => Task.FromResult(session is not null
                ? AdminLoginResult.Success(session)
                : AdminLoginResult.Fail(AdminLoginError.InvalidCredentials, "Sai thông tin đăng nhập."));

        public Task<AdminAuthSession?> GetValidSessionAsync(CancellationToken ct = default)
            => Task.FromResult(session);

        public Task<AdminAuthSession?> TryRefreshSessionAsync(CancellationToken ct = default)
            => Task.FromResult(session);

        public Task LogoutAsync(CancellationToken ct = default)
        {
            SessionChanged?.Invoke(null);
            return Task.CompletedTask;
        }
    }

    private sealed class StubKanjiClient(
        Func<AdminKanjiQuery, AdminKanjiOperationResult<AdminPagedKanjiDto>> handler,
        Func<int, AdminKanjiOperationResult<AdminKanjiDetailWithETagDto>>? detailHandler = null,
        Func<int, AdminKanjiOperationResult<IReadOnlyList<AdminKanjiRevisionItemDto>>>? revisionsHandler = null,
        Func<int, int, string, string?, AdminKanjiOperationResult<AdminKanjiDetailWithETagDto>>? rollbackHandler = null) : IAdminKanjiClient
    {
        public AdminKanjiQuery? LastQuery { get; private set; }

        public Task<AdminKanjiOperationResult<AdminPagedKanjiDto>> ListKanjiAsync(
            AdminKanjiQuery query,
            CancellationToken ct = default)
        {
            LastQuery = query;
            return Task.FromResult(handler(query));
        }

        public Task<AdminKanjiOperationResult<AdminKanjiDetailWithETagDto>> GetKanjiDetailAsync(
            int id,
            CancellationToken ct = default)
            => Task.FromResult(detailHandler is not null
                ? detailHandler(id)
                : AdminKanjiOperationResult<AdminKanjiDetailWithETagDto>.Fail(
                    AdminKanjiOperationError.NotFound, "Not found", "kanji-not-found"));

        public Task<AdminKanjiOperationResult<IReadOnlyList<AdminKanjiRevisionItemDto>>> ListRevisionsAsync(
            int id,
            CancellationToken ct = default)
            => Task.FromResult(revisionsHandler is not null
                ? revisionsHandler(id)
                : AdminKanjiOperationResult<IReadOnlyList<AdminKanjiRevisionItemDto>>.Success([]));

        public Task<AdminKanjiOperationResult<AdminKanjiDetailWithETagDto>> RollbackRevisionAsync(
            int id,
            int targetVersion,
            string eTag,
            string? reason = null,
            CancellationToken ct = default)
            => Task.FromResult(rollbackHandler is not null
                ? rollbackHandler(id, targetVersion, eTag, reason)
                : AdminKanjiOperationResult<AdminKanjiDetailWithETagDto>.Fail(
                    AdminKanjiOperationError.RevisionNotFound, "Not found", "kanji-revision-not-found"));
    }

    private static AdminAuthSession CreateSession(params string[] roles)
    {
        var userId = Guid.NewGuid();
        var exp = DateTimeOffset.UtcNow.AddMinutes(15);
        return new AdminAuthSession(
            userId,
            "editor@renmei.vn",
            "Lê Biên Tập",
            roles,
            FakeJwtFactory.CreateUnsignedStructuralJwt(userId, exp, roles),
            "refresh-token",
            exp);
    }

    private static async Task<string> RenderAsync<TComponent>(
        AdminAuthSession? session,
        IAdminKanjiClient kanjiClient,
        AdminKanjiManagementState? state = null,
        IDictionary<string, object?>? parameters = null,
        string currentUri = "http://localhost:5010/kanji")
        where TComponent : IComponent
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddCascadingAuthenticationState();
        services.AddRenmeiAdminAuthorization();
        services.AddSingleton<NavigationManager>(new StubNavigationManager(currentUri));

        var authSvc = new StubAdminAuthService(session);
        services.AddSingleton<IAdminAuthService>(authSvc);
        services.AddSingleton(kanjiClient);
        services.AddScoped(_ => state ?? new AdminKanjiManagementState(kanjiClient));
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

    [Theory]
    [Trait("Requirement", "FR-010")]
    [Trait("Requirement", "FR-005")]
    [InlineData("Editor")]
    [InlineData("Admin")]
    public async Task KanjiManagement_renders_kanji_list_level_status_badges_media_readiness_and_filter_controls_for_Editor_and_Admin(
        string role)
    {
        var items = new[]
        {
            new AdminKanjiSummaryItemDto(101, "日", 5, "Published", 3, ["NHẬT"], true, true, true),
            new AdminKanjiSummaryItemDto(102, "川", 5, "InReview", 1, ["XUYÊN"], true, false, true),
            new AdminKanjiSummaryItemDto(103, "曖", 1, "Draft", 1, [], false, false, false),
            new AdminKanjiSummaryItemDto(104, "旧", 2, "Archived", 2, ["CỰU"], true, true, true)
        };

        var client = new StubKanjiClient(q =>
            AdminKanjiOperationResult<AdminPagedKanjiDto>.Success(
                new AdminPagedKanjiDto(items, q.Page, q.PageSize, TotalItems: 80, TotalPages: 4)));

        var html = await RenderAsync<KanjiManagement>(CreateSession(role), client);

        Assert.Contains("data-testid=\"page-kanji-management\"", html, StringComparison.Ordinal);
        Assert.Contains("Tổng: 80 chữ Kanji", html, StringComparison.Ordinal);

        // Thanh công cụ tìm kiếm, lọc cấp độ JLPT, lọc trạng thái và lọc nhanh bằng pill
        Assert.Contains("data-testid=\"kanji-status-pills\"", html, StringComparison.Ordinal);
        Assert.Contains("data-testid=\"kanji-filter-toolbar\"", html, StringComparison.Ordinal);
        Assert.Contains("data-testid=\"input-search-kanji\"", html, StringComparison.Ordinal);
        Assert.Contains("data-testid=\"select-filter-level\"", html, StringComparison.Ordinal);
        Assert.Contains("data-testid=\"select-filter-kanji-status\"", html, StringComparison.Ordinal);
        Assert.Contains("data-testid=\"select-kanji-page-size\"", html, StringComparison.Ordinal);

        // Dữ liệu bảng chữ Hán, âm Hán Việt, cấp độ N5..N1, trạng thái biên tập và cờ kiểm tra đủ 3/3 media (FR-005 AC-01)
        Assert.Contains("data-testid=\"kanji-row-101\"", html, StringComparison.Ordinal);
        Assert.Contains("日", html, StringComparison.Ordinal);
        Assert.Contains("NHẬT", html, StringComparison.Ordinal);
        Assert.Contains("N5", html, StringComparison.Ordinal);
        Assert.Contains("Published", html, StringComparison.Ordinal);
        Assert.Contains("(Đủ 3/3)", html, StringComparison.Ordinal);
        Assert.Contains("v3", html, StringComparison.Ordinal);

        Assert.Contains("data-testid=\"kanji-row-102\"", html, StringComparison.Ordinal);
        Assert.Contains("川", html, StringComparison.Ordinal);
        Assert.Contains("InReview", html, StringComparison.Ordinal);
        Assert.Contains("✗ GIF nét viết", html, StringComparison.Ordinal);
        Assert.Contains("(Thiếu media 2/3)", html, StringComparison.Ordinal);

        Assert.Contains("data-testid=\"kanji-row-103\"", html, StringComparison.Ordinal);
        Assert.Contains("曖", html, StringComparison.Ordinal);
        Assert.Contains("N1", html, StringComparison.Ordinal);
        Assert.Contains("Draft", html, StringComparison.Ordinal);
        Assert.Contains("(Thiếu media 0/3)", html, StringComparison.Ordinal);

        Assert.Contains("data-testid=\"kanji-row-104\"", html, StringComparison.Ordinal);
        Assert.Contains("Archived", html, StringComparison.Ordinal);

        // Phân trang
        Assert.Contains("Trang <strong>1</strong> / <strong>4</strong>", html, StringComparison.Ordinal);
        Assert.Contains("data-testid=\"btn-kanji-next-page\"", html, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Requirement", "FR-010")]
    public async Task KanjiManagement_applies_deep_linked_query_parameters_and_renders_active_filter_chips_and_empty_state()
    {
        var client = new StubKanjiClient(q =>
            AdminKanjiOperationResult<AdminPagedKanjiDto>.Success(
                new AdminPagedKanjiDto([], q.Page, q.PageSize, TotalItems: 0, TotalPages: 0)));

        var html = await RenderAsync<KanjiManagement>(
            CreateSession("Editor"),
            client,
            currentUri: "http://localhost:5010/kanji?level=3&status=InReview&q=%E1%BA%A2NH&page=1");

        Assert.NotNull(client.LastQuery);
        Assert.Equal(3, client.LastQuery.Level);
        Assert.Equal("InReview", client.LastQuery.Status);
        Assert.Equal("ẢNH", client.LastQuery.Q);

        Assert.Contains("data-testid=\"kanji-active-filters\"", html, StringComparison.Ordinal);
        Assert.Contains("data-testid=\"chip-applied-level\"", html, StringComparison.Ordinal);
        Assert.Contains("N3", html, StringComparison.Ordinal);
        Assert.Contains("data-testid=\"chip-applied-status\"", html, StringComparison.Ordinal);
        Assert.Contains("InReview (Chờ duyệt)", html, StringComparison.Ordinal);
        Assert.Contains("data-testid=\"chip-applied-query\"", html, StringComparison.Ordinal);
        Assert.Contains("\"ẢNH\"", html, StringComparison.Ordinal);
        Assert.Contains("data-testid=\"kanji-empty-row\"", html, StringComparison.Ordinal);
        Assert.Contains("Không tìm thấy chữ Kanji nào khớp với bộ lọc hoặc từ khóa hiện tại.", html, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Requirement", "FR-010")]
    public async Task KanjiManagementPanel_renders_error_alert_when_API_returns_failure()
    {
        var client = new StubKanjiClient(_ =>
            AdminKanjiOperationResult<AdminPagedKanjiDto>.Fail(
                AdminKanjiOperationError.ApiUnavailable,
                "Không thể kết nối tới máy chủ API để tải danh sách Kanji.",
                "api-unavailable"));

        var state = new AdminKanjiManagementState(client);
        await state.InitializeAsync();

        var html = await RenderAsync<KanjiManagementPanel>(
            CreateSession("Admin"),
            client,
            state,
            new Dictionary<string, object?>
            {
                [nameof(KanjiManagementPanel.StateOverride)] = state,
                [nameof(KanjiManagementPanel.AutoInitialize)] = false
            });

        Assert.Contains("data-testid=\"kanji-error-alert\"", html, StringComparison.Ordinal);
        Assert.Contains("Không thể kết nối tới máy chủ API", html, StringComparison.Ordinal);
        Assert.Contains("(api-unavailable)", html, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Requirement", "FR-010")]
    public async Task KanjiManagementPanel_renders_revision_history_panel_and_rollback_confirmation_modal()
    {
        var nowUtc = new DateTime(2026, 12, 27, 9, 30, 0, DateTimeKind.Utc);
        var kanjiSummary = new AdminKanjiSummaryItemDto(101, "日", 5, "Published", 2, ["NHẬT"], true, true, true);
        var detail = new AdminKanjiDetailDto(
            101, "日", 5, "Published", 2, 4, "日", "Bản v2", "/img.webp", "/a.gif", "/a.mp3", 1,
            null, nowUtc, nowUtc, nowUtc,
            [new AdminKanjiReadingDto("On", "ニチ", "nichi")],
            [new AdminKanjiMeaningDto("vi", "HanViet", "NHẬT")],
            []);
        var rev1 = new AdminKanjiRevisionItemDto(
            Guid.NewGuid(),
            101,
            1,
            "{\"id\":101,\"character\":\"日\",\"jlptLevel\":5,\"version\":1,\"mnemonicVi\":\"Mặt trời bản v1\",\"mnemonicImageUrl\":\"/img.webp\",\"strokeOrderAnimationUrl\":\"/a.gif\",\"audioUrl\":\"/a.mp3\",\"readings\":[{\"type\":\"On\",\"kana\":\"ニチ\"}],\"meanings\":[{\"language\":\"vi\",\"type\":\"HanViet\",\"text\":\"NHẬT\",\"sortOrder\":0}],\"exampleWords\":[]}",
            null,
            nowUtc);

        var client = new StubKanjiClient(
            q => AdminKanjiOperationResult<AdminPagedKanjiDto>.Success(
                new AdminPagedKanjiDto([kanjiSummary], q.Page, q.PageSize, 1, 1)),
            detailHandler: _ => AdminKanjiOperationResult<AdminKanjiDetailWithETagDto>.Success(
                new AdminKanjiDetailWithETagDto(detail, "\"AAAAAAAAB9E=\"")),
            revisionsHandler: _ => AdminKanjiOperationResult<IReadOnlyList<AdminKanjiRevisionItemDto>>.Success([rev1]));

        var state = new AdminKanjiManagementState(client);
        await state.InitializeAsync();
        await state.OpenRevisionsAsync(kanjiSummary);
        state.OpenRollbackConfirmation(rev1);

        var html = await RenderAsync<KanjiManagementPanel>(
            CreateSession("Editor"),
            client,
            state,
            new Dictionary<string, object?>
            {
                [nameof(KanjiManagementPanel.StateOverride)] = state,
                [nameof(KanjiManagementPanel.AutoInitialize)] = false
            });

        Assert.Contains("data-testid=\"kanji-revisions-panel\"", html, StringComparison.Ordinal);
        Assert.Contains("data-testid=\"kanji-revision-item-1\"", html, StringComparison.Ordinal);
        Assert.Contains("Mặt trời bản v1", html, StringComparison.Ordinal);
        Assert.Contains("data-testid=\"btn-rollback-revision-1\"", html, StringComparison.Ordinal);
        Assert.Contains("data-testid=\"modal-confirm-kanji-rollback\"", html, StringComparison.Ordinal);
        Assert.Contains("data-testid=\"input-rollback-reason\"", html, StringComparison.Ordinal);
        Assert.Contains("Xác nhận khôi phục v1", html, StringComparison.Ordinal);
    }
}
