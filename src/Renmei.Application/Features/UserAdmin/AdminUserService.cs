using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Renmei.Application.Abstractions;
using Renmei.Application.Common;
using Renmei.Application.Features.Auth;
using Renmei.Domain.Auditing;
using Renmei.Domain.Enums;
using Renmei.Domain.Exceptions;
using Renmei.Domain.Users;

namespace Renmei.Application.Features.UserAdmin;

public sealed class AdminUserService(
    IApplicationDbContext db,
    IRefreshTokenStore refreshTokenStore,
    ICurrentUser currentUser,
    TimeProvider? clock = null) : IAdminUserService
{
    private static readonly JsonSerializerOptions AuditJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly TimeProvider _clock = clock ?? TimeProvider.System;

    public async Task<PagedResult<AdminUserDto>> ListAsync(ListAdminUsersRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);

        var query = db.Users.AsNoTracking();
        var total = await query.CountAsync(ct);

        var users = await query
            .Include(u => u.Roles)
            .OrderByDescending(u => u.CreatedAt)
            .ThenBy(u => u.Id)
            .Skip((request.Page - 1) * request.PageSize)
            .Take(request.PageSize)
            .ToListAsync(ct);

        var roleMap = await db.Roles
            .AsNoTracking()
            .OrderBy(r => r.Id)
            .ToDictionaryAsync(r => r.Id, r => r.Name, ct);

        var items = users
            .Select(u => MapToDto(u, roleMap))
            .ToList();

        return new PagedResult<AdminUserDto>(items, request.Page, request.PageSize, total);
    }

    public async Task<AdminUserResult<AdminUserDto>> UpdateRolesAsync(
        Guid userId,
        UpdateUserRolesRequest request,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (currentUser.UserId is not { } actorId || actorId == Guid.Empty)
        {
            return new(default, AdminUserError.ActorRequired, "Authenticated administrator identity is required.");
        }

        var user = await db.Users
            .Include(u => u.Roles)
            .FirstOrDefaultAsync(u => u.Id == userId, ct);

        if (user is null)
        {
            return new(default, AdminUserError.NotFound, "User not found.");
        }

        if (user.Id == actorId)
        {
            return new(default, AdminUserError.SelfRoleChangeForbidden, "Administrators cannot change their own roles.");
        }

        if (user.Status == UserStatus.Deleted)
        {
            return new(default, AdminUserError.UserDeleted, "Cannot modify roles of a deleted user account.");
        }

        if (request.RoleIds is null || request.RoleIds.Count == 0)
        {
            return new(default, AdminUserError.InvalidRoles, "At least one roleId must be specified.");
        }

        var distinctRoleIds = request.RoleIds.Distinct().OrderBy(x => x).ToList();
        var validRoles = await db.Roles
            .AsNoTracking()
            .Where(r => distinctRoleIds.Contains(r.Id))
            .OrderBy(r => r.Id)
            .ToListAsync(ct);

        if (validRoles.Count != distinctRoleIds.Count)
        {
            return new(default, AdminUserError.InvalidRoles, "One or more specified roleIds do not exist.");
        }

        if (user.HasRole(RoleIds.Admin) && !distinctRoleIds.Contains(RoleIds.Admin))
        {
            var hasOtherActiveAdmin = await HasAnotherActiveAdminAsync(user.Id, ct);
            if (!hasOtherActiveAdmin)
            {
                return new(default, AdminUserError.LastAdminProtected, "Cannot remove Admin role from the last active administrator.");
            }
        }

        var previousRoleIds = user.Roles.Select(r => r.RoleId).OrderBy(x => x).ToList();
        try
        {
            user.ReplaceRolesByAdmin(distinctRoleIds, actorId);
        }
        catch (DomainException ex)
        {
            return MapDomainException(ex);
        }

        var nowUtc = _clock.GetUtcNow().UtcDateTime;
        var roleNames = validRoles.Select(r => r.Name).ToList();

        await db.ExecuteInTransactionAsync(async token =>
        {
            AddAuditLog(
                actorId,
                "UPDATE_USER_ROLES",
                user.Id,
                new { previousRoleIds, newRoleIds = distinctRoleIds, roles = roleNames },
                nowUtc);

            return await db.SaveChangesAsync(token);
        }, ct);

        return new(new AdminUserDto(
            user.Id,
            user.Email,
            user.DisplayName,
            user.CurrentLevel,
            user.Status,
            roleNames,
            user.CreatedAt));
    }

    public async Task<AdminUserResult<AdminUserDto>> UpdateStatusAsync(
        Guid userId,
        UpdateUserStatusRequest request,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (currentUser.UserId is not { } actorId || actorId == Guid.Empty)
        {
            return new(default, AdminUserError.ActorRequired, "Authenticated administrator identity is required.");
        }

        var user = await db.Users
            .Include(u => u.Roles)
            .FirstOrDefaultAsync(u => u.Id == userId, ct);

        if (user is null)
        {
            return new(default, AdminUserError.NotFound, "User not found.");
        }

        if (user.Id == actorId)
        {
            return new(
                default,
                AdminUserError.SelfLockForbidden,
                "Administrators cannot lock or change the status of their own account.");
        }

        if (user.Status == UserStatus.Deleted)
        {
            return new(default, AdminUserError.UserDeleted, "Cannot change the status of a deleted user account.");
        }

        if (request.Status is not { } targetStatus
            || !Enum.IsDefined(targetStatus)
            || targetStatus is not (UserStatus.Active or UserStatus.Locked))
        {
            return new(default, AdminUserError.InvalidStatus, "Status must be either Active or Locked.");
        }

        if (targetStatus == UserStatus.Locked && user.HasRole(RoleIds.Admin))
        {
            var hasOtherActiveAdmin = await HasAnotherActiveAdminAsync(user.Id, ct);
            if (!hasOtherActiveAdmin)
            {
                return new(default, AdminUserError.LastAdminProtected, "Cannot lock the last active administrator.");
            }
        }

        var previousStatus = user.Status;
        try
        {
            user.UpdateStatusByAdmin(targetStatus, actorId);
        }
        catch (DomainException ex)
        {
            return MapDomainException(ex);
        }

        var nowUtc = _clock.GetUtcNow().UtcDateTime;
        var auditAction = targetStatus == UserStatus.Locked ? "LOCK_USER" : "UNLOCK_USER";

        await db.ExecuteInTransactionAsync(async token =>
        {
            var revokedRefreshTokens = targetStatus == UserStatus.Locked
                ? await refreshTokenStore.RevokeAllActiveAsync(user.Id, nowUtc, token)
                : 0;

            AddAuditLog(
                actorId,
                auditAction,
                user.Id,
                new
                {
                    previousStatus = previousStatus.ToString(),
                    newStatus = targetStatus.ToString(),
                    revokedRefreshTokens
                },
                nowUtc);

            return await db.SaveChangesAsync(token);
        }, ct);

        var roleMap = await db.Roles
            .AsNoTracking()
            .OrderBy(r => r.Id)
            .ToDictionaryAsync(r => r.Id, r => r.Name, ct);

        return new(MapToDto(user, roleMap));
    }

    private Task<bool> HasAnotherActiveAdminAsync(Guid excludedUserId, CancellationToken ct)
        => db.Users
            .AsNoTracking()
            .AnyAsync(
                u => u.Id != excludedUserId
                     && u.Status == UserStatus.Active
                     && u.Roles.Any(r => r.RoleId == RoleIds.Admin),
                ct);

    private void AddAuditLog(Guid actorId, string action, Guid targetUserId, object details, DateTime nowUtc)
    {
        var detailsJson = JsonSerializer.Serialize(details, AuditJsonOptions);
        db.AuditLogs.Add(new AuditLog(
            actorId,
            action,
            "User",
            targetUserId.ToString(),
            detailsJson,
            currentUser.IpAddress,
            nowUtc));
    }

    private static AdminUserDto MapToDto(User user, IReadOnlyDictionary<int, string> roleMap)
    {
        var roles = user.Roles
            .OrderBy(r => r.RoleId)
            .Select(r => roleMap.TryGetValue(r.RoleId, out var name) ? name : null)
            .Where(name => name is not null)
            .Select(name => name!)
            .ToList();

        return new AdminUserDto(
            user.Id,
            user.Email,
            user.DisplayName,
            user.CurrentLevel,
            user.Status,
            roles,
            user.CreatedAt);
    }

    private static AdminUserResult<AdminUserDto> MapDomainException(DomainException ex) => ex.Code switch
    {
        "admin-self-lock-forbidden" => new(default, AdminUserError.SelfLockForbidden, ex.Message),
        "admin-self-role-change-forbidden" => new(default, AdminUserError.SelfRoleChangeForbidden, ex.Message),
        "user-deleted" => new(default, AdminUserError.UserDeleted, ex.Message),
        "user-roles-empty" => new(default, AdminUserError.InvalidRoles, ex.Message),
        "user-invalid-status" => new(default, AdminUserError.InvalidStatus, ex.Message),
        _ => new(default, AdminUserError.InvalidStatus, ex.Message)
    };
}
