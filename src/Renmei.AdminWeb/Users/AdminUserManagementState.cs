using Renmei.AdminWeb.Auth;

namespace Renmei.AdminWeb.Users;

public sealed class AdminUserManagementState(
    IAdminUsersClient usersClient,
    IAdminAuthService authService)
{
    private List<AdminUserItemDto> _items = [];

    public Guid? CurrentAdminUserId { get; private set; }

    public IReadOnlyList<AdminUserItemDto> Items => _items;

    public int Page { get; private set; } = 1;

    public int PageSize { get; set; } = 20;

    public int TotalItems { get; private set; }

    public int TotalPages { get; private set; }

    public string SearchText { get; set; } = string.Empty;

    public string StatusFilter { get; set; } = string.Empty;

    public string RoleFilter { get; set; } = string.Empty;

    public bool IsLoading { get; private set; }

    public bool IsMutating { get; private set; }

    public string? ErrorMessage { get; private set; }

    public string? ErrorCode { get; private set; }

    public string? SuccessMessage { get; private set; }

    public AdminPendingUserAction? PendingAction { get; private set; }

    public AdminRoleEditDraft? RoleDraft { get; private set; }

    public bool HasPreviousPage => Page > 1;

    public bool HasNextPage => TotalPages > 0 && Page < TotalPages;

    public bool IsSelf(Guid userId)
        => CurrentAdminUserId.HasValue && CurrentAdminUserId.Value == userId;

    public async Task InitializeAsync(Guid? fallbackAdminUserId = null, CancellationToken ct = default)
    {
        var session = await authService.GetValidSessionAsync(ct);
        CurrentAdminUserId = session?.UserId ?? fallbackAdminUserId;
        await LoadPageAsync(1, ct);
    }

    public async Task LoadPageAsync(int page = 1, CancellationToken ct = default)
    {
        var normalizedPage = Math.Max(1, page);
        var normalizedPageSize = PageSize is < 1 or > 100 ? 20 : PageSize;
        PageSize = normalizedPageSize;

        IsLoading = true;
        ErrorMessage = null;
        ErrorCode = null;

        try
        {
            var query = new AdminUsersQuery(
                Page: normalizedPage,
                PageSize: normalizedPageSize,
                Status: string.IsNullOrWhiteSpace(StatusFilter) ? null : StatusFilter.Trim(),
                Role: string.IsNullOrWhiteSpace(RoleFilter) ? null : RoleFilter.Trim(),
                Q: string.IsNullOrWhiteSpace(SearchText) ? null : SearchText.Trim());

            var res = await usersClient.ListUsersAsync(query, ct);
            if (!res.IsSuccess || res.Value is null)
            {
                ErrorMessage = res.ErrorMessage ?? "Không thể tải danh sách người dùng.";
                ErrorCode = res.ErrorCode;
                return;
            }

            _items = res.Value.Items.ToList();
            Page = res.Value.Page;
            PageSize = res.Value.PageSize;
            TotalItems = res.Value.TotalItems;
            TotalPages = res.Value.TotalPages;
        }
        finally
        {
            IsLoading = false;
        }
    }

    public Task ApplyFiltersAsync(CancellationToken ct = default)
    {
        ClearAlerts();
        return LoadPageAsync(1, ct);
    }

    public Task ResetFiltersAsync(CancellationToken ct = default)
    {
        SearchText = string.Empty;
        StatusFilter = string.Empty;
        RoleFilter = string.Empty;
        ClearAlerts();
        return LoadPageAsync(1, ct);
    }

    public void OpenLockConfirmation(AdminUserItemDto user)
    {
        ArgumentNullException.ThrowIfNull(user);
        ClearAlerts();
        RoleDraft = null;

        if (IsSelf(user.Id))
        {
            SetError(
                "admin-self-lock-forbidden",
                "Không thể tự khóa hoặc tự thay đổi trạng thái tài khoản Admin đang đăng nhập (AC-03).");
            return;
        }

        if (user.IsDeleted)
        {
            SetError(
                "user-deleted",
                "Tài khoản đã bị xóa mềm trước đó nên không thể khóa.");
            return;
        }

        PendingAction = new AdminPendingUserAction(user, AdminUserActionKind.Lock);
    }

    public void OpenUnlockConfirmation(AdminUserItemDto user)
    {
        ArgumentNullException.ThrowIfNull(user);
        ClearAlerts();
        RoleDraft = null;

        if (IsSelf(user.Id))
        {
            SetError(
                "admin-self-lock-forbidden",
                "Không thể tự thay đổi trạng thái tài khoản Admin đang đăng nhập (AC-03).");
            return;
        }

        if (user.IsDeleted)
        {
            SetError(
                "user-deleted",
                "Tài khoản đã bị xóa mềm trước đó nên không thể mở khóa.");
            return;
        }

        PendingAction = new AdminPendingUserAction(user, AdminUserActionKind.Unlock);
    }

    public void OpenDeleteConfirmation(AdminUserItemDto user)
    {
        ArgumentNullException.ThrowIfNull(user);
        ClearAlerts();
        RoleDraft = null;

        if (IsSelf(user.Id))
        {
            SetError(
                "admin-self-delete-forbidden",
                "Không thể tự xóa tài khoản Admin đang đăng nhập (AC-03).");
            return;
        }

        if (user.IsDeleted)
        {
            SetError(
                "user-deleted",
                "Tài khoản này đã ở trạng thái Deleted.");
            return;
        }

        PendingAction = new AdminPendingUserAction(user, AdminUserActionKind.Delete);
    }

    public void CancelPendingAction()
    {
        PendingAction = null;
    }

    public async Task ConfirmPendingActionAsync(CancellationToken ct = default)
    {
        if (PendingAction is not { } action || IsMutating)
        {
            return;
        }

        ClearAlerts();
        IsMutating = true;

        try
        {
            AdminUserOperationResult<AdminUserItemDto> res = action.Kind switch
            {
                AdminUserActionKind.Lock => await usersClient.UpdateUserStatusAsync(
                    action.TargetUser.Id,
                    AdminUserStatuses.Locked,
                    ct),
                AdminUserActionKind.Unlock => await usersClient.UpdateUserStatusAsync(
                    action.TargetUser.Id,
                    AdminUserStatuses.Active,
                    ct),
                AdminUserActionKind.Delete => await usersClient.DeleteUserAsync(
                    action.TargetUser.Id,
                    ct),
                _ => AdminUserOperationResult<AdminUserItemDto>.Fail(
                    AdminUserOperationError.ValidationFailed,
                    "Thao tác không được hỗ trợ.",
                    "unsupported-action")
            };

            PendingAction = null;

            if (!res.IsSuccess || res.Value is null)
            {
                SetError(res.ErrorCode, res.ErrorMessage ?? "Thao tác không thành công.");
                return;
            }

            ReplaceOrReloadItem(res.Value);
            SuccessMessage = action.Kind switch
            {
                AdminUserActionKind.Lock =>
                    $"Đã khóa tài khoản {res.Value.Email} (Status = Locked) và thu hồi toàn bộ Refresh Token đang hoạt động.",
                AdminUserActionKind.Unlock =>
                    $"Đã mở khóa tài khoản {res.Value.Email} (Status = Active).",
                AdminUserActionKind.Delete =>
                    $"Đã xóa mềm tài khoản {res.Value.Email} (Status = Deleted) và thu hồi toàn bộ Refresh Token đang hoạt động.",
                _ => "Cập nhật tài khoản thành công."
            };
        }
        finally
        {
            IsMutating = false;
        }
    }

    public void OpenRoleEditor(AdminUserItemDto user)
    {
        ArgumentNullException.ThrowIfNull(user);
        ClearAlerts();
        PendingAction = null;

        if (IsSelf(user.Id))
        {
            SetError(
                "admin-self-role-change-forbidden",
                "Không thể tự hạ quyền hoặc tự thay đổi vai trò tài khoản Admin đang đăng nhập (AC-03).");
            return;
        }

        if (user.IsDeleted)
        {
            SetError(
                "user-deleted",
                "Không thể phân quyền cho tài khoản đã xóa mềm.");
            return;
        }

        RoleDraft = new AdminRoleEditDraft(user);
    }

    public void CancelRoleEditor()
    {
        RoleDraft = null;
    }

    public async Task SaveRolesAsync(CancellationToken ct = default)
    {
        if (RoleDraft is not { } draft || IsMutating)
        {
            return;
        }

        ClearAlerts();

        if (IsSelf(draft.TargetUser.Id))
        {
            RoleDraft = null;
            SetError(
                "admin-self-role-change-forbidden",
                "Không thể tự hạ quyền hoặc tự thay đổi vai trò tài khoản Admin đang đăng nhập (AC-03).");
            return;
        }

        var selectedRoleIds = draft.BuildSelectedRoleIds();
        if (selectedRoleIds.Count == 0)
        {
            SetError(
                "invalid-roles",
                "Vui lòng chọn ít nhất một vai trò (User, Editor hoặc Admin).");
            return;
        }

        IsMutating = true;
        try
        {
            var res = await usersClient.UpdateUserRolesAsync(draft.TargetUser.Id, selectedRoleIds, ct);
            if (!res.IsSuccess || res.Value is null)
            {
                SetError(res.ErrorCode, res.ErrorMessage ?? "Cập nhật vai trò không thành công.");
                return;
            }

            RoleDraft = null;
            ReplaceOrReloadItem(res.Value);
            SuccessMessage = $"Đã cập nhật vai trò cho {res.Value.Email}: {string.Join(", ", res.Value.Roles)} (áp dụng từ lượt cấp JWT kế tiếp).";
        }
        finally
        {
            IsMutating = false;
        }
    }

    public void ClearAlerts()
    {
        ErrorMessage = null;
        ErrorCode = null;
        SuccessMessage = null;
    }

    private void SetError(string? code, string message)
    {
        ErrorCode = code;
        ErrorMessage = message;
        SuccessMessage = null;
    }

    private void ReplaceOrReloadItem(AdminUserItemDto updated)
    {
        var idx = _items.FindIndex(u => u.Id == updated.Id);
        if (idx >= 0)
        {
            _items[idx] = updated;
        }
    }
}
