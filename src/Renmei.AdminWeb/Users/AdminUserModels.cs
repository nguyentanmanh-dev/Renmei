namespace Renmei.AdminWeb.Users;

public static class AdminUserStatuses
{
    public const string Active = "Active";
    public const string Locked = "Locked";
    public const string Deleted = "Deleted";
}

public static class AdminRoleCatalog
{
    public const int UserRoleId = 1;
    public const int EditorRoleId = 2;
    public const int AdminRoleId = 3;

    public const string UserRoleName = "User";
    public const string EditorRoleName = "Editor";
    public const string AdminRoleName = "Admin";

    public static int? TryGetRoleId(string? roleName)
    {
        if (string.IsNullOrWhiteSpace(roleName))
        {
            return null;
        }

        return roleName.Trim() switch
        {
            var r when string.Equals(r, UserRoleName, StringComparison.OrdinalIgnoreCase) => UserRoleId,
            var r when string.Equals(r, EditorRoleName, StringComparison.OrdinalIgnoreCase) => EditorRoleId,
            var r when string.Equals(r, AdminRoleName, StringComparison.OrdinalIgnoreCase) => AdminRoleId,
            _ => null
        };
    }
}

public sealed record AdminUsersQuery(
    int Page = 1,
    int PageSize = 20,
    string? Status = null,
    string? Role = null,
    string? Q = null);

public sealed record AdminUserItemDto(
    Guid Id,
    string Email,
    string? DisplayName,
    int? CurrentLevel,
    string Status,
    IReadOnlyList<string> Roles,
    DateTime CreatedAt)
{
    public string EffectiveDisplayName
        => !string.IsNullOrWhiteSpace(DisplayName) ? DisplayName.Trim() : "—";

    public string JlptLevelLabel
        => CurrentLevel is >= 1 and <= 5 ? $"N{CurrentLevel}" : "Chưa chọn";

    public bool IsActive
        => string.Equals(Status, AdminUserStatuses.Active, StringComparison.OrdinalIgnoreCase);

    public bool IsLocked
        => string.Equals(Status, AdminUserStatuses.Locked, StringComparison.OrdinalIgnoreCase);

    public bool IsDeleted
        => string.Equals(Status, AdminUserStatuses.Deleted, StringComparison.OrdinalIgnoreCase);

    public bool HasRole(string roleName)
        => Roles.Any(r => string.Equals(r, roleName, StringComparison.OrdinalIgnoreCase));

    public bool IsAdmin => HasRole(AdminRoleCatalog.AdminRoleName);

    public bool IsEditor => HasRole(AdminRoleCatalog.EditorRoleName);

    public IReadOnlyList<int> ToRoleIds()
        => Roles
            .Select(AdminRoleCatalog.TryGetRoleId)
            .Where(id => id.HasValue)
            .Select(id => id!.Value)
            .Distinct()
            .OrderBy(id => id)
            .ToList();
}

public sealed record AdminPagedUsersDto(
    IReadOnlyList<AdminUserItemDto> Items,
    int Page,
    int PageSize,
    int TotalItems,
    int TotalPages);

public sealed record ApiUpdateUserStatusRequest(string Status);

public sealed record ApiUpdateUserRolesRequest(IReadOnlyList<int> RoleIds);

public sealed record ApiProblemDetailsDto(
    string? Type = null,
    string? Title = null,
    int? Status = null,
    string? Detail = null);

public enum AdminUserOperationError
{
    NotFound,
    Unauthorized,
    Forbidden,
    SelfLockForbidden,
    SelfDeleteForbidden,
    SelfRoleChangeForbidden,
    LastAdminProtected,
    UserDeleted,
    ValidationFailed,
    ApiUnavailable
}

public sealed record AdminUserOperationResult<T>(
    bool IsSuccess,
    T? Value = default,
    AdminUserOperationError? Error = null,
    string? ErrorCode = null,
    string? ErrorMessage = null)
{
    public static AdminUserOperationResult<T> Success(T value)
        => new(true, value);

    public static AdminUserOperationResult<T> Fail(
        AdminUserOperationError error,
        string errorMessage,
        string? errorCode = null)
        => new(false, default, error, errorCode, errorMessage);
}

public enum AdminUserActionKind
{
    Lock,
    Unlock,
    Delete
}

public sealed record AdminPendingUserAction(
    AdminUserItemDto TargetUser,
    AdminUserActionKind Kind);

public sealed class AdminRoleEditDraft(AdminUserItemDto targetUser)
{
    public AdminUserItemDto TargetUser { get; } = targetUser ?? throw new ArgumentNullException(nameof(targetUser));

    public bool IncludeUser { get; set; } = targetUser.HasRole(AdminRoleCatalog.UserRoleName);

    public bool IncludeEditor { get; set; } = targetUser.HasRole(AdminRoleCatalog.EditorRoleName);

    public bool IncludeAdmin { get; set; } = targetUser.HasRole(AdminRoleCatalog.AdminRoleName);

    public IReadOnlyList<int> BuildSelectedRoleIds()
    {
        var ids = new List<int>(3);
        if (IncludeUser)
        {
            ids.Add(AdminRoleCatalog.UserRoleId);
        }

        if (IncludeEditor)
        {
            ids.Add(AdminRoleCatalog.EditorRoleId);
        }

        if (IncludeAdmin)
        {
            ids.Add(AdminRoleCatalog.AdminRoleId);
        }

        return ids;
    }
}
