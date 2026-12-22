using System.ComponentModel.DataAnnotations;
using Renmei.Domain.Enums;

namespace Renmei.Application.Features.UserAdmin;

public enum AdminUserError
{
    NotFound,
    ActorRequired,
    SelfLockForbidden,
    SelfDeleteForbidden,
    SelfRoleChangeForbidden,
    LastAdminProtected,
    UserDeleted,
    InvalidRoles,
    InvalidStatus
}

public sealed record AdminUserResult<T>(T? Value, AdminUserError? Error = null, string? Detail = null)
{
    public bool IsSuccess => Error is null;
}

public sealed class ListAdminUsersRequest
{
    [Range(1, int.MaxValue)]
    public int Page { get; init; } = 1;

    [Range(1, 100)]
    public int PageSize { get; init; } = 20;

    public UserStatus? Status { get; init; }

    public string? Role { get; init; }

    [MaxLength(100)]
    public string? Q { get; init; }
}

public sealed record UpdateUserRolesRequest(
    [Required] IReadOnlyList<int>? RoleIds);

public sealed record UpdateUserStatusRequest(
    [Required] UserStatus? Status);

public sealed record AdminUserDto(
    Guid Id,
    string Email,
    string? DisplayName,
    int? CurrentLevel,
    UserStatus Status,
    IReadOnlyList<string> Roles,
    DateTime CreatedAt);
