using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Renmei.Application.Abstractions;
using Renmei.Application.Features.Auth;
using Renmei.Application.Features.Placement;
using Renmei.Application.Features.Profile;

namespace Renmei.WebApi.Controllers;

[ApiController]
[Route("api/v1/me")]
[Authorize]
public sealed class MeController(
    ICurrentUser currentUser,
    IApplicationDbContext db,
    IPlacementService? placementService = null,
    IUserProfileService? profileService = null) : ControllerBase
{
    [HttpGet(Name = "getMe")]
    [ProducesResponseType<UserProfileDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<UserProfileDto>> GetMe(CancellationToken ct)
    {
        if (currentUser.UserId is not { } userId)
        {
            return Unauthorized();
        }

        var user = await db.Users
            .AsNoTracking()
            .Include(u => u.Roles)
            .FirstOrDefaultAsync(u => u.Id == userId, ct);

        if (user is null || !user.CanSignIn)
        {
            return Unauthorized();
        }

        var roleIds = user.Roles.Select(r => r.RoleId).ToList();
        var roles = await db.Roles
            .AsNoTracking()
            .Where(r => roleIds.Contains(r.Id))
            .OrderBy(r => r.Id)
            .Select(r => r.Name)
            .ToListAsync(ct);

        return Ok(UserProfileDto.FromUser(user, roles));
    }

    [HttpPatch(Name = "updateMe")]
    [ProducesResponseType<UserProfileDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<UserProfileDto>> UpdateMe(
        UpdateProfileRequest request,
        CancellationToken ct)
    {
        if (profileService is null)
        {
            throw new InvalidOperationException("IUserProfileService is required for UpdateMe.");
        }

        var res = await profileService.UpdateMeAsync(request, ct);
        if (res.IsSuccess)
        {
            return Ok(res.Value);
        }

        return res.Error switch
        {
            ProfileError.Unauthorized => Problem(
                statusCode: StatusCodes.Status401Unauthorized,
                type: "auth-unauthorized",
                title: "Authenticated active user account is required.",
                detail: res.Detail),
            _ => Problem(
                statusCode: StatusCodes.Status400BadRequest,
                type: "validation-error",
                title: "Invalid profile update request.",
                detail: res.Detail)
        };
    }

    [HttpPut("level", Name = "chooseLevel")]
    [ProducesResponseType<UserProfileDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<UserProfileDto>> ChooseLevel(
        ChooseLevelRequest request,
        CancellationToken ct)
    {
        if (placementService is null)
        {
            throw new InvalidOperationException("IPlacementService is required for ChooseLevel.");
        }

        var res = await placementService.ChooseLevelAsync(request, ct);
        if (res.IsSuccess)
        {
            return Ok(res.Value);
        }

        return res.Error switch
        {
            PlacementError.Unauthorized => Problem(
                statusCode: StatusCodes.Status401Unauthorized,
                type: "auth-unauthorized",
                title: "Authenticated active user account is required.",
                detail: res.Detail),
            _ => Problem(
                statusCode: StatusCodes.Status400BadRequest,
                type: "validation-error",
                title: "Invalid starting JLPT level selection.",
                detail: res.Detail)
        };
    }

    [HttpDelete(Name = "deleteMyAccount")]
    [ProducesResponseType(StatusCodes.Status202Accepted)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> DeleteMyAccount(CancellationToken ct)
    {
        if (profileService is null)
        {
            throw new InvalidOperationException("IUserProfileService is required for DeleteMyAccount.");
        }

        var res = await profileService.DeleteMyAccountAsync(ct);
        if (res.IsSuccess)
        {
            return Accepted();
        }

        return res.Error switch
        {
            ProfileError.AdminSelfDeleteForbidden => Problem(
                statusCode: StatusCodes.Status409Conflict,
                type: "admin-self-delete-forbidden",
                title: "Administrators cannot delete their own account.",
                detail: res.Detail),
            _ => Problem(
                statusCode: StatusCodes.Status401Unauthorized,
                type: "auth-unauthorized",
                title: "Authenticated active user account is required.",
                detail: res.Detail)
        };
    }
}
