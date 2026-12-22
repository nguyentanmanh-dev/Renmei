using Renmei.Application.Common;

namespace Renmei.Application.Features.UserAdmin;

public interface IAdminUserService
{
    Task<PagedResult<AdminUserDto>> ListAsync(ListAdminUsersRequest request, CancellationToken ct);
    Task<AdminUserResult<AdminUserDto>> UpdateRolesAsync(Guid userId, UpdateUserRolesRequest request, CancellationToken ct);
    Task<AdminUserResult<AdminUserDto>> UpdateStatusAsync(Guid userId, UpdateUserStatusRequest request, CancellationToken ct);
    Task<AdminUserResult<AdminUserDto>> DeleteAsync(Guid userId, CancellationToken ct);
}
