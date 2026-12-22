namespace Renmei.AdminWeb.Users;

public interface IAdminUsersClient
{
    Task<AdminUserOperationResult<AdminPagedUsersDto>> ListUsersAsync(
        AdminUsersQuery query,
        CancellationToken ct = default);

    Task<AdminUserOperationResult<AdminUserItemDto>> UpdateUserStatusAsync(
        Guid userId,
        string targetStatus,
        CancellationToken ct = default);

    Task<AdminUserOperationResult<AdminUserItemDto>> UpdateUserRolesAsync(
        Guid userId,
        IReadOnlyList<int> roleIds,
        CancellationToken ct = default);

    Task<AdminUserOperationResult<AdminUserItemDto>> DeleteUserAsync(
        Guid userId,
        CancellationToken ct = default);
}
