using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Renmei.AdminWeb.Auth;
using Renmei.AdminWeb.Tests.Auth;
using Renmei.AdminWeb.Users;

namespace Renmei.AdminWeb.Tests.Users;

public sealed class AdminUsersClientAndStateTests
{
    private static readonly DateTime FixedCreated = new(2026, 12, 20, 8, 30, 0, DateTimeKind.Utc);
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private sealed class RecordingHttpHandler(
        Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        public List<(HttpMethod Method, Uri? Uri, string? Body)> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            var body = request.Content is null
                ? null
                : await request.Content.ReadAsStringAsync(cancellationToken);

            Requests.Add((request.Method, request.RequestUri, body));
            return responder(request);
        }
    }

    private sealed class SingleClientFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name)
            => new(handler, disposeHandler: false)
            {
                BaseAddress = new Uri("http://localhost:5000/")
            };
    }

    private sealed class StubAuthService(AdminAuthSession? session) : IAdminAuthService
    {
        public event Action<AdminAuthSession?>? SessionChanged;

        public Task<AdminLoginResult> LoginAsync(string email, string password, CancellationToken ct = default)
            => Task.FromResult(session is not null
                ? AdminLoginResult.Success(session)
                : AdminLoginResult.Fail(AdminLoginError.InvalidCredentials, "Invalid"));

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

    private sealed class FakeAdminUsersClient : IAdminUsersClient
    {
        public AdminUsersQuery? LastListQuery { get; private set; }
        public List<(Guid UserId, string Status)> StatusUpdates { get; } = [];
        public List<(Guid UserId, IReadOnlyList<int> RoleIds)> RoleUpdates { get; } = [];
        public List<Guid> DeletedUsers { get; } = [];

        public Func<AdminUsersQuery, AdminUserOperationResult<AdminPagedUsersDto>> OnList { get; set; } =
            q => AdminUserOperationResult<AdminPagedUsersDto>.Success(new([], q.Page, q.PageSize, 0, 0));

        public Func<Guid, string, AdminUserOperationResult<AdminUserItemDto>> OnUpdateStatus { get; set; } =
            (id, status) => AdminUserOperationResult<AdminUserItemDto>.Success(
                new AdminUserItemDto(id, "learner@renmei.vn", "Học Viên", 5, status, ["User"], FixedCreated));

        public Func<Guid, IReadOnlyList<int>, AdminUserOperationResult<AdminUserItemDto>> OnUpdateRoles { get; set; } =
            (id, roleIds) =>
            {
                var names = roleIds.Select(r => r switch
                {
                    1 => "User",
                    2 => "Editor",
                    3 => "Admin",
                    _ => "User"
                }).ToList();
                return AdminUserOperationResult<AdminUserItemDto>.Success(
                    new AdminUserItemDto(id, "learner@renmei.vn", "Học Viên", 5, "Active", names, FixedCreated));
            };

        public Func<Guid, AdminUserOperationResult<AdminUserItemDto>> OnDelete { get; set; } =
            id => AdminUserOperationResult<AdminUserItemDto>.Success(
                new AdminUserItemDto(id, "learner@renmei.vn", "Học Viên", 5, "Deleted", ["User"], FixedCreated));

        public Task<AdminUserOperationResult<AdminPagedUsersDto>> ListUsersAsync(AdminUsersQuery query, CancellationToken ct = default)
        {
            LastListQuery = query;
            return Task.FromResult(OnList(query));
        }

        public Task<AdminUserOperationResult<AdminUserItemDto>> UpdateUserStatusAsync(Guid userId, string targetStatus, CancellationToken ct = default)
        {
            StatusUpdates.Add((userId, targetStatus));
            return Task.FromResult(OnUpdateStatus(userId, targetStatus));
        }

        public Task<AdminUserOperationResult<AdminUserItemDto>> UpdateUserRolesAsync(Guid userId, IReadOnlyList<int> roleIds, CancellationToken ct = default)
        {
            RoleUpdates.Add((userId, roleIds));
            return Task.FromResult(OnUpdateRoles(userId, roleIds));
        }

        public Task<AdminUserOperationResult<AdminUserItemDto>> DeleteUserAsync(Guid userId, CancellationToken ct = default)
        {
            DeletedUsers.Add(userId);
            return Task.FromResult(OnDelete(userId));
        }
    }

    private static AdminAuthSession CreateAdminSession(Guid? adminId = null)
    {
        var id = adminId ?? Guid.NewGuid();
        var exp = DateTimeOffset.UtcNow.AddMinutes(15);
        return new AdminAuthSession(
            id,
            "admin@renmei.vn",
            "Quản Trị Viên",
            ["Admin"],
            FakeJwtFactory.CreateUnsignedStructuralJwt(id, exp, "Admin"),
            "refresh-token",
            exp);
    }

    private static HttpResponseMessage JsonResponse<T>(HttpStatusCode status, T payload, string mediaType = "application/json")
        => new(status)
        {
            Content = new StringContent(JsonSerializer.Serialize(payload, JsonOptions), Encoding.UTF8, mediaType)
        };

    [Fact]
    [Trait("Requirement", "FR-011")]
    public async Task AdminUsersClient_List_UpdateStatus_UpdateRoles_and_Delete_send_expected_HTTP_requests()
    {
        var adminSession = CreateAdminSession();
        var targetId = Guid.NewGuid();

        var expectedItem = new AdminUserItemDto(targetId, "learner@renmei.vn", "Minh Anh", 4, "Locked", ["User", "Editor"], FixedCreated);
        var expectedPage = new AdminPagedUsersDto([expectedItem], 2, 10, 11, 2);

        var handler = new RecordingHttpHandler(req =>
        {
            if (req.Method == HttpMethod.Get)
            {
                return JsonResponse(HttpStatusCode.OK, expectedPage);
            }

            return JsonResponse(HttpStatusCode.OK, expectedItem);
        });

        var sut = new AdminUsersClient(
            new SingleClientFactory(handler),
            new StubAuthService(adminSession),
            NullLogger<AdminUsersClient>.Instance);

        var listRes = await sut.ListUsersAsync(new AdminUsersQuery(Page: 2, PageSize: 10, Status: "Locked", Role: "Editor", Q: "Minh Anh"));
        Assert.True(listRes.IsSuccess);
        Assert.Single(listRes.Value!.Items);
        Assert.Equal("N4", listRes.Value.Items[0].JlptLevelLabel);
        Assert.Equal("/api/v1/admin/users?page=2&pageSize=10&status=Locked&role=Editor&q=Minh%20Anh", handler.Requests[0].Uri!.PathAndQuery);

        var statusRes = await sut.UpdateUserStatusAsync(targetId, "locked");
        Assert.True(statusRes.IsSuccess);
        Assert.Equal(HttpMethod.Patch, handler.Requests[1].Method);
        Assert.Equal($"/api/v1/admin/users/{targetId:D}/status", handler.Requests[1].Uri!.AbsolutePath);
        Assert.Contains("\"status\":\"Locked\"", handler.Requests[1].Body, StringComparison.Ordinal);

        var rolesRes = await sut.UpdateUserRolesAsync(targetId, [2, 1, 2]);
        Assert.True(rolesRes.IsSuccess);
        Assert.Equal(HttpMethod.Put, handler.Requests[2].Method);
        Assert.Equal($"/api/v1/admin/users/{targetId:D}/roles", handler.Requests[2].Uri!.AbsolutePath);
        Assert.Contains("\"roleIds\":[1,2]", handler.Requests[2].Body, StringComparison.Ordinal);

        var delRes = await sut.DeleteUserAsync(targetId);
        Assert.True(delRes.IsSuccess);
        Assert.Equal(HttpMethod.Delete, handler.Requests[3].Method);
        Assert.Equal($"/api/v1/admin/users/{targetId:D}", handler.Requests[3].Uri!.AbsolutePath);
    }

    [Fact]
    [Trait("Requirement", "FR-011")]
    public async Task AdminUsersClient_blocks_self_lock_self_delete_and_self_role_change_without_network_calls()
    {
        var adminId = Guid.NewGuid();
        var adminSession = CreateAdminSession(adminId);
        var handler = new RecordingHttpHandler(_ => throw new InvalidOperationException("Must not call HTTP for self-mutation."));

        var sut = new AdminUsersClient(
            new SingleClientFactory(handler),
            new StubAuthService(adminSession),
            NullLogger<AdminUsersClient>.Instance);

        var selfLock = await sut.UpdateUserStatusAsync(adminId, AdminUserStatuses.Locked);
        Assert.False(selfLock.IsSuccess);
        Assert.Equal(AdminUserOperationError.SelfLockForbidden, selfLock.Error);
        Assert.Equal("admin-self-lock-forbidden", selfLock.ErrorCode);

        var selfRoles = await sut.UpdateUserRolesAsync(adminId, [AdminRoleCatalog.UserRoleId]);
        Assert.False(selfRoles.IsSuccess);
        Assert.Equal(AdminUserOperationError.SelfRoleChangeForbidden, selfRoles.Error);
        Assert.Equal("admin-self-role-change-forbidden", selfRoles.ErrorCode);

        var selfDelete = await sut.DeleteUserAsync(adminId);
        Assert.False(selfDelete.IsSuccess);
        Assert.Equal(AdminUserOperationError.SelfDeleteForbidden, selfDelete.Error);
        Assert.Equal("admin-self-delete-forbidden", selfDelete.ErrorCode);

        Assert.Empty(handler.Requests);
    }

    [Theory]
    [Trait("Requirement", "FR-011")]
    [InlineData(HttpStatusCode.Conflict, "admin-self-lock-forbidden", AdminUserOperationError.SelfLockForbidden)]
    [InlineData(HttpStatusCode.Conflict, "admin-self-delete-forbidden", AdminUserOperationError.SelfDeleteForbidden)]
    [InlineData(HttpStatusCode.Conflict, "admin-self-role-change-forbidden", AdminUserOperationError.SelfRoleChangeForbidden)]
    [InlineData(HttpStatusCode.Conflict, "admin-last-active-protected", AdminUserOperationError.LastAdminProtected)]
    [InlineData(HttpStatusCode.Conflict, "user-deleted", AdminUserOperationError.UserDeleted)]
    [InlineData(HttpStatusCode.NotFound, "user-not-found", AdminUserOperationError.NotFound)]
    [InlineData(HttpStatusCode.Unauthorized, null, AdminUserOperationError.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden, null, AdminUserOperationError.Forbidden)]
    [InlineData(HttpStatusCode.BadRequest, "invalid-user-status", AdminUserOperationError.ValidationFailed)]
    public async Task AdminUsersClient_maps_RFC7807_ProblemDetails_errors_accurately(
        HttpStatusCode statusCode,
        string? problemType,
        AdminUserOperationError expectedError)
    {
        var handler = new RecordingHttpHandler(_ => JsonResponse(
            statusCode,
            new ApiProblemDetailsDto(problemType, "Error", (int)statusCode, "Chi tiết lỗi từ máy chủ"),
            "application/problem+json"));

        // Truyền session = null để kiểm tra nhánh ánh xạ phản hồi ProblemDetails từ Backend
        var sut = new AdminUsersClient(
            new SingleClientFactory(handler),
            new StubAuthService(session: null),
            NullLogger<AdminUsersClient>.Instance);

        var res = await sut.UpdateUserStatusAsync(Guid.NewGuid(), AdminUserStatuses.Locked);
        Assert.False(res.IsSuccess);
        Assert.Equal(expectedError, res.Error);
    }

    [Fact]
    [Trait("Requirement", "FR-011")]
    public async Task AdminUserManagementState_handles_list_filters_lock_unlock_delete_roles_and_enforces_AC03_self_protection()
    {
        var adminId = Guid.NewGuid();
        var learnerId = Guid.NewGuid();

        var adminItem = new AdminUserItemDto(adminId, "admin@renmei.vn", "Quản Trị", null, "Active", ["Admin"], FixedCreated);
        var learnerItem = new AdminUserItemDto(learnerId, "learner@renmei.vn", "Học Viên", 5, "Active", ["User"], FixedCreated);

        var fakeClient = new FakeAdminUsersClient
        {
            OnList = q => AdminUserOperationResult<AdminPagedUsersDto>.Success(
                new AdminPagedUsersDto([adminItem, learnerItem], q.Page, q.PageSize, 2, 1))
        };
        var state = new AdminUserManagementState(fakeClient, new StubAuthService(CreateAdminSession(adminId)));

        await state.InitializeAsync();
        Assert.Equal(adminId, state.CurrentAdminUserId);
        Assert.Equal(2, state.Items.Count);
        Assert.True(state.IsSelf(adminId));
        Assert.False(state.IsSelf(learnerId));

        // 1. Chặn tự khóa / tự xóa / tự hạ quyền trên chính Admin đang đăng nhập (AC-03)
        state.OpenLockConfirmation(adminItem);
        Assert.Null(state.PendingAction);
        Assert.Equal("admin-self-lock-forbidden", state.ErrorCode);

        state.OpenDeleteConfirmation(adminItem);
        Assert.Null(state.PendingAction);
        Assert.Equal("admin-self-delete-forbidden", state.ErrorCode);

        state.OpenRoleEditor(adminItem);
        Assert.Null(state.RoleDraft);
        Assert.Equal("admin-self-role-change-forbidden", state.ErrorCode);

        // 2. Xác nhận Lock tài khoản học viên -> cập nhật trạng thái sang Locked + thông báo thu hồi Refresh Token (AC-01)
        state.OpenLockConfirmation(learnerItem);
        Assert.NotNull(state.PendingAction);
        Assert.Equal(AdminUserActionKind.Lock, state.PendingAction.Kind);

        await state.ConfirmPendingActionAsync();
        Assert.Null(state.PendingAction);
        Assert.Single(fakeClient.StatusUpdates);
        Assert.Equal((learnerId, "Locked"), fakeClient.StatusUpdates[0]);
        Assert.Equal("Locked", state.Items[1].Status);
        Assert.Contains("Refresh Token", state.SuccessMessage, StringComparison.Ordinal);

        // 3. Mở khóa (Unlock) lại tài khoản học viên -> Status = Active
        state.OpenUnlockConfirmation(state.Items[1]);
        Assert.Equal(AdminUserActionKind.Unlock, state.PendingAction!.Kind);
        await state.ConfirmPendingActionAsync();
        Assert.Equal("Active", state.Items[1].Status);

        // 4. Phân quyền học viên thêm vai trò Editor (chặn trường hợp bỏ chọn hết vai trò)
        state.OpenRoleEditor(state.Items[1]);
        Assert.NotNull(state.RoleDraft);
        state.RoleDraft.IncludeUser = false;
        state.RoleDraft.IncludeEditor = false;
        state.RoleDraft.IncludeAdmin = false;
        await state.SaveRolesAsync();
        Assert.Equal("invalid-roles", state.ErrorCode);

        state.RoleDraft.IncludeUser = true;
        state.RoleDraft.IncludeEditor = true;
        await state.SaveRolesAsync();
        Assert.Null(state.RoleDraft);
        Assert.Equal(["User", "Editor"], state.Items[1].Roles);

        // 5. Xóa mềm tài khoản học viên -> Status = Deleted
        state.OpenDeleteConfirmation(state.Items[1]);
        Assert.Equal(AdminUserActionKind.Delete, state.PendingAction!.Kind);
        await state.ConfirmPendingActionAsync();
        Assert.Equal("Deleted", state.Items[1].Status);
        Assert.Single(fakeClient.DeletedUsers, learnerId);

        // 6. Áp dụng & đặt lại bộ lọc
        state.SearchText = "learner";
        state.StatusFilter = "Locked";
        state.RoleFilter = "User";
        await state.ApplyFiltersAsync();
        Assert.Equal("learner", fakeClient.LastListQuery!.Q);
        Assert.Equal("Locked", fakeClient.LastListQuery.Status);
        Assert.Equal("User", fakeClient.LastListQuery.Role);

        await state.ResetFiltersAsync();
        Assert.Null(fakeClient.LastListQuery.Q);
        Assert.Null(fakeClient.LastListQuery.Status);
        Assert.Null(fakeClient.LastListQuery.Role);
    }
}
