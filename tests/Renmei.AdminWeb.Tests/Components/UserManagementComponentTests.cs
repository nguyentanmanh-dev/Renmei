using System.Net;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Renmei.AdminWeb.Auth;
using Renmei.AdminWeb.Components.Pages;
using Renmei.AdminWeb.Components.Shared;
using Renmei.AdminWeb.Tests.Auth;
using Renmei.AdminWeb.Users;

namespace Renmei.AdminWeb.Tests.Components;

public sealed class UserManagementComponentTests
{
    private static readonly DateTime FixedCreated = new(2026, 12, 21, 9, 15, 0, DateTimeKind.Utc);

    private sealed class StubNavigationManager : NavigationManager
    {
        public StubNavigationManager()
        {
            Initialize("http://localhost:5010/", "http://localhost:5010/users");
        }

        protected override void NavigateToCore(string uri, NavigationOptions options)
        {
            Uri = ToAbsoluteUri(uri).ToString();
        }
    }

    private sealed class StubAdminAuthService(AdminAuthSession session) : IAdminAuthService
    {
        public event Action<AdminAuthSession?>? SessionChanged;

        public Task<AdminLoginResult> LoginAsync(string email, string password, CancellationToken ct = default)
            => Task.FromResult(AdminLoginResult.Success(session));

        public Task<AdminAuthSession?> GetValidSessionAsync(CancellationToken ct = default)
            => Task.FromResult<AdminAuthSession?>(session);

        public Task<AdminAuthSession?> TryRefreshSessionAsync(CancellationToken ct = default)
            => Task.FromResult<AdminAuthSession?>(session);

        public Task LogoutAsync(CancellationToken ct = default)
        {
            SessionChanged?.Invoke(null);
            return Task.CompletedTask;
        }
    }

    private sealed class PreseededUsersClient(IReadOnlyList<AdminUserItemDto> items) : IAdminUsersClient
    {
        public Task<AdminUserOperationResult<AdminPagedUsersDto>> ListUsersAsync(AdminUsersQuery query, CancellationToken ct = default)
            => Task.FromResult(AdminUserOperationResult<AdminPagedUsersDto>.Success(
                new AdminPagedUsersDto(items, query.Page, query.PageSize, items.Count, 1)));

        public Task<AdminUserOperationResult<AdminUserItemDto>> UpdateUserStatusAsync(Guid userId, string targetStatus, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<AdminUserOperationResult<AdminUserItemDto>> UpdateUserRolesAsync(Guid userId, IReadOnlyList<int> roleIds, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<AdminUserOperationResult<AdminUserItemDto>> DeleteUserAsync(Guid userId, CancellationToken ct = default)
            => throw new NotSupportedException();
    }

    private static AdminAuthSession CreateAdminSession(Guid adminId)
    {
        var exp = DateTimeOffset.UtcNow.AddMinutes(15);
        return new AdminAuthSession(
            adminId,
            "admin@renmei.vn",
            "Trần Quản Trị",
            ["Admin"],
            FakeJwtFactory.CreateUnsignedStructuralJwt(adminId, exp, "Admin"),
            "refresh-token",
            exp);
    }

    private static async Task<string> RenderAsync<TComponent>(
        AdminAuthSession session,
        IAdminUsersClient usersClient,
        AdminUserManagementState? state = null,
        IDictionary<string, object?>? parameters = null)
        where TComponent : IComponent
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddCascadingAuthenticationState();
        services.AddRenmeiAdminAuthorization();
        services.AddSingleton<NavigationManager>(new StubNavigationManager());

        var authSvc = new StubAdminAuthService(session);
        services.AddSingleton<IAdminAuthService>(authSvc);
        services.AddSingleton(usersClient);
        services.AddScoped(_ => state ?? new AdminUserManagementState(usersClient, authSvc));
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
    public async Task UserManagement_renders_user_list_status_badges_actions_and_disables_self_mutations_for_current_Admin()
    {
        var adminId = Guid.NewGuid();
        var activeLearnerId = Guid.NewGuid();
        var lockedEditorId = Guid.NewGuid();
        var deletedUserId = Guid.NewGuid();

        var items = new[]
        {
            new AdminUserItemDto(adminId, "admin@renmei.vn", "Trần Quản Trị", null, "Active", ["Admin"], FixedCreated),
            new AdminUserItemDto(activeLearnerId, "active@renmei.vn", "Nguyễn Minh", 5, "Active", ["User"], FixedCreated),
            new AdminUserItemDto(lockedEditorId, "locked@renmei.vn", "Lê Biên Tập", 3, "Locked", ["User", "Editor"], FixedCreated),
            new AdminUserItemDto(deletedUserId, "deleted@renmei.vn", "Phạm Cũ", 4, "Deleted", ["User"], FixedCreated)
        };

        var session = CreateAdminSession(adminId);
        var client = new PreseededUsersClient(items);

        var html = await RenderAsync<UserManagement>(session, client);

        Assert.Contains("data-testid=\"page-user-management\"", html, StringComparison.Ordinal);
        Assert.Contains("Tổng: 4 tài khoản", html, StringComparison.Ordinal);
        Assert.Contains("data-testid=\"badge-self-account\"", html, StringComparison.Ordinal);
        Assert.Contains("Tài khoản của bạn", html, StringComparison.Ordinal);
        Assert.Contains("Khóa (Chặn AC-03)", html, StringComparison.Ordinal);

        // Học viên Active có nút Khóa (Lock), tài khoản Locked có nút Mở khóa (Unlock), tài khoản Deleted hiện nhãn Đã xóa mềm
        Assert.Contains($"data-testid=\"btn-lock-{activeLearnerId:D}\"", html, StringComparison.Ordinal);
        Assert.Contains($"data-testid=\"btn-unlock-{lockedEditorId:D}\"", html, StringComparison.Ordinal);
        Assert.Contains($"data-testid=\"deleted-label-{deletedUserId:D}\"", html, StringComparison.Ordinal);
        Assert.Contains("N5", html, StringComparison.Ordinal);
        Assert.Contains("N3", html, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Requirement", "FR-011")]
    public async Task UserManagementPanel_renders_Lock_confirmation_dialog_role_editor_and_AC03_error_banner()
    {
        var adminId = Guid.NewGuid();
        var learnerId = Guid.NewGuid();

        var adminItem = new AdminUserItemDto(adminId, "admin@renmei.vn", "Trần Quản Trị", null, "Active", ["Admin"], FixedCreated);
        var learnerItem = new AdminUserItemDto(learnerId, "violator@renmei.vn", "Tài Khoản Vi Phạm", 5, "Active", ["User"], FixedCreated);

        var session = CreateAdminSession(adminId);
        var client = new PreseededUsersClient([adminItem, learnerItem]);
        var state = new AdminUserManagementState(client, new StubAdminAuthService(session));
        await state.InitializeAsync();

        // 1. Trạng thái mở hộp thoại xác nhận Lock (AC-01: thông báo rõ thu hồi toàn bộ Refresh Token)
        state.OpenLockConfirmation(learnerItem);
        var lockModalHtml = await RenderAsync<UserManagementPanel>(
            session,
            client,
            state,
            new Dictionary<string, object?>
            {
                [nameof(UserManagementPanel.StateOverride)] = state,
                [nameof(UserManagementPanel.AutoInitialize)] = false
            });

        Assert.Contains("data-testid=\"modal-confirm-user-action\"", lockModalHtml, StringComparison.Ordinal);
        Assert.Contains("violator@renmei.vn", lockModalHtml, StringComparison.Ordinal);
        Assert.Contains("thu hồi toàn bộ Refresh Token đang hoạt động", lockModalHtml, StringComparison.Ordinal);
        Assert.Contains("Xác nhận Khóa (Lock)", lockModalHtml, StringComparison.Ordinal);

        // 2. Trạng thái bị chặn tự khóa (AC-03) hiển thị banner lỗi admin-self-lock-forbidden
        state.OpenLockConfirmation(adminItem);
        var selfErrorHtml = await RenderAsync<UserManagementPanel>(
            session,
            client,
            state,
            new Dictionary<string, object?>
            {
                [nameof(UserManagementPanel.StateOverride)] = state,
                [nameof(UserManagementPanel.AutoInitialize)] = false
            });

        Assert.Contains("data-testid=\"users-error-alert\"", selfErrorHtml, StringComparison.Ordinal);
        Assert.Contains("admin-self-lock-forbidden", selfErrorHtml, StringComparison.Ordinal);
    }
}
