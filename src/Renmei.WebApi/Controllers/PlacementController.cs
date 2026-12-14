using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Renmei.Application.Features.Auth;
using Renmei.Application.Features.Placement;

namespace Renmei.WebApi.Controllers;

[ApiController]
[Route("api/v1/placement-test")]
[Authorize]
[ProducesResponseType(StatusCodes.Status401Unauthorized)]
public sealed class PlacementController(IPlacementService service) : ControllerBase
{
    [HttpPost("attempts", Name = "startPlacementTest")]
    [ProducesResponseType<PlacementAttemptDto>(StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<PlacementAttemptDto>> StartAttempt(CancellationToken ct)
    {
        var res = await service.StartAttemptAsync(ct);
        if (res.IsSuccess)
        {
            return Created($"/api/v1/placement-test/attempts/{res.Value!.AttemptId}", res.Value);
        }

        return MapError(res);
    }

    [HttpPost("attempts/{attemptId:guid}/submit", Name = "submitPlacementTest")]
    [ProducesResponseType<PlacementResultDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<PlacementResultDto>> SubmitAttempt(
        Guid attemptId,
        PlacementSubmitRequest request,
        CancellationToken ct)
    {
        var res = await service.SubmitAttemptAsync(attemptId, request, ct);
        return res.IsSuccess ? Ok(res.Value) : MapError(res);
    }

    [HttpPost("skip", Name = "skipPlacementTest")]
    [ProducesResponseType<UserProfileDto>(StatusCodes.Status200OK)]
    public async Task<ActionResult<UserProfileDto>> SkipPlacement(CancellationToken ct)
    {
        var res = await service.SkipPlacementAsync(ct);
        return res.IsSuccess ? Ok(res.Value) : MapError(res);
    }

    private ActionResult MapError<T>(PlacementServiceResult<T> res) => res.Error switch
    {
        PlacementError.Unauthorized => Problem(
            statusCode: StatusCodes.Status401Unauthorized,
            type: "auth-unauthorized",
            title: "Authenticated active user account is required.",
            detail: res.Detail),
        PlacementError.AttemptNotFound => Problem(
            statusCode: StatusCodes.Status404NotFound,
            type: "placement-attempt-not-found",
            title: "Placement test attempt was not found.",
            detail: res.Detail),
        PlacementError.AttemptForbidden => Problem(
            statusCode: StatusCodes.Status403Forbidden,
            type: "placement-attempt-forbidden",
            title: "Cannot access another user's placement test attempt.",
            detail: res.Detail),
        PlacementError.AttemptNotInProgress => Problem(
            statusCode: StatusCodes.Status409Conflict,
            type: "placement-attempt-not-in-progress",
            title: "Placement test attempt is no longer in progress.",
            detail: res.Detail),
        PlacementError.QuestionBankNotReady => Problem(
            statusCode: StatusCodes.Status409Conflict,
            type: "placement-bank-insufficient",
            title: "Fixed placement question bank is not ready.",
            detail: res.Detail),
        _ => Problem(
            statusCode: StatusCodes.Status400BadRequest,
            type: "validation-error",
            title: "Invalid placement test request.",
            detail: res.Detail)
    };
}
