using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Renmei.Application.Common;
using Renmei.Application.Features.UserAdmin;
using Renmei.WebApi.Common;

namespace Renmei.WebApi.Controllers;

[ApiController]
[Route("api/v1/admin/users")]
[Authorize(Policy = AuthorizationPolicies.AdminOnly)]
[ProducesResponseType(StatusCodes.Status401Unauthorized)]
[ProducesResponseType(StatusCodes.Status403Forbidden)]
public sealed class AdminUserController(IAdminUserService service) : ControllerBase
{
    [HttpGet(Name = "adminListUsers")]
    [ProducesResponseType<PagedResult<AdminUserDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<PagedResult<AdminUserDto>>> List(
        [FromQuery] ListAdminUsersRequest request,
        CancellationToken ct)
        => Ok(await service.ListAsync(request, ct));

    [HttpPut("{id:guid}/roles", Name = "adminUpdateUserRoles")]
    [ProducesResponseType<AdminUserDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<AdminUserDto>> UpdateRoles(
        Guid id,
        UpdateUserRolesRequest body,
        CancellationToken ct)
    {
        var res = await service.UpdateRolesAsync(id, body, ct);
        return res.IsSuccess ? Ok(res.Value) : MapError(res);
    }

    [HttpPatch("{id:guid}/status", Name = "adminUpdateUserStatus")]
    [ProducesResponseType<AdminUserDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<AdminUserDto>> UpdateStatus(
        Guid id,
        UpdateUserStatusRequest body,
        CancellationToken ct)
    {
        var res = await service.UpdateStatusAsync(id, body, ct);
        return res.IsSuccess ? Ok(res.Value) : MapError(res);
    }

    [HttpDelete("{id:guid}", Name = "adminDeleteUser")]
    [ProducesResponseType<AdminUserDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<AdminUserDto>> Delete(
        Guid id,
        CancellationToken ct)
    {
        var res = await service.DeleteAsync(id, ct);
        return res.IsSuccess ? Ok(res.Value) : MapError(res);
    }

    private ActionResult MapError<T>(AdminUserResult<T> res) => res.Error switch
    {
        AdminUserError.NotFound => Problem(
            statusCode: StatusCodes.Status404NotFound,
            type: "user-not-found",
            title: "User not found.",
            detail: res.Detail),
        AdminUserError.ActorRequired => Problem(
            statusCode: StatusCodes.Status401Unauthorized,
            type: "admin-actor-required",
            title: "Authenticated administrator identity is required.",
            detail: res.Detail),
        AdminUserError.SelfLockForbidden => Problem(
            statusCode: StatusCodes.Status409Conflict,
            type: "admin-self-lock-forbidden",
            title: "Administrators cannot lock or change the status of their own account.",
            detail: res.Detail),
        AdminUserError.SelfDeleteForbidden => Problem(
            statusCode: StatusCodes.Status409Conflict,
            type: "admin-self-delete-forbidden",
            title: "Administrators cannot delete their own account.",
            detail: res.Detail),
        AdminUserError.SelfRoleChangeForbidden => Problem(
            statusCode: StatusCodes.Status409Conflict,
            type: "admin-self-role-change-forbidden",
            title: "Administrators cannot change their own roles.",
            detail: res.Detail),
        AdminUserError.LastAdminProtected => Problem(
            statusCode: StatusCodes.Status409Conflict,
            type: "admin-last-active-protected",
            title: "The last active administrator cannot be locked, deleted, or demoted.",
            detail: res.Detail),
        AdminUserError.UserDeleted => Problem(
            statusCode: StatusCodes.Status409Conflict,
            type: "user-deleted",
            title: "Deleted user account cannot be modified.",
            detail: res.Detail),
        AdminUserError.InvalidRoles => Problem(
            statusCode: StatusCodes.Status400BadRequest,
            type: "invalid-roles",
            title: "Invalid role assignment.",
            detail: res.Detail),
        _ => Problem(
            statusCode: StatusCodes.Status400BadRequest,
            type: "invalid-user-status",
            title: "Invalid user status.",
            detail: res.Detail)
    };
}
