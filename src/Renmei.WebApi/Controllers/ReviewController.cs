using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Renmei.Application.Features.Learning;

namespace Renmei.WebApi.Controllers;

[ApiController]
[Route("api/v1/reviews")]
[Authorize]
[ProducesResponseType(StatusCodes.Status401Unauthorized)]
public sealed class ReviewController(ISm2EngineService service) : ControllerBase
{
    [HttpPost(Name = "submitReview")]
    [ProducesResponseType<ReviewResultDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ReviewResultDto>> SubmitReview(
        ReviewRequest request,
        CancellationToken ct)
    {
        var res = await service.SubmitReviewAsync(request, ct);
        return res.IsSuccess ? Ok(res.Value) : MapError(res);
    }

    [HttpPost("batch", Name = "submitReviewBatch")]
    [ProducesResponseType<ReviewBatchResultDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ReviewBatchResultDto>> SubmitReviewBatch(
        ReviewBatchRequest request,
        CancellationToken ct)
    {
        var res = await service.SubmitBatchAsync(request, ct);
        return res.IsSuccess ? Ok(res.Value) : MapError(res);
    }

    private ActionResult MapError<T>(LearningResult<T> res) => res.Error switch
    {
        LearningError.Unauthorized => Problem(
            statusCode: StatusCodes.Status401Unauthorized,
            type: "auth-unauthorized",
            title: "Authenticated active user account is required.",
            detail: res.Detail),
        LearningError.KanjiNotFound => Problem(
            statusCode: StatusCodes.Status404NotFound,
            type: "kanji-not-found",
            title: "Published Kanji not found.",
            detail: res.Detail),
        LearningError.ClientEventConflict => Problem(
            statusCode: StatusCodes.Status409Conflict,
            type: "review-client-event-conflict",
            title: "ClientEventId has already been used for a different review context.",
            detail: res.Detail),
        _ => Problem(
            statusCode: StatusCodes.Status400BadRequest,
            type: "validation-error",
            title: "Invalid review data.",
            detail: res.Detail)
    };
}
