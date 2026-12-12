using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Renmei.Application.Features.Learning;

namespace Renmei.WebApi.Controllers;

[ApiController]
[Route("api/v1/learning")]
[Authorize]
[ProducesResponseType(StatusCodes.Status401Unauthorized)]
public sealed class LearningController(IDailyQueueService service) : ControllerBase
{
    [HttpPost("start", Name = "startLearningNewKanji")]
    [ProducesResponseType<DailyQueueDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<DailyQueueDto>> StartLearning(
        StartLearningRequest request,
        CancellationToken ct)
    {
        var res = await service.StartLearningNewKanjiAsync(request, ct);
        return res.IsSuccess ? Ok(res.Value) : MapError(res);
    }

    private ActionResult MapError<T>(LearningResult<T> res) => res.Error switch
    {
        LearningError.Unauthorized => Problem(
            statusCode: StatusCodes.Status401Unauthorized,
            type: "auth-unauthorized",
            title: "Authenticated active user account is required.",
            detail: res.Detail),
        LearningError.KanjiLevelLocked => Problem(
            statusCode: StatusCodes.Status403Forbidden,
            type: "kanji-level-locked",
            title: "One or more Kanji cards exceed the user's unlocked JLPT level.",
            detail: res.Detail),
        LearningError.KanjiNotFound => Problem(
            statusCode: StatusCodes.Status404NotFound,
            type: "kanji-not-found",
            title: "Published Kanji not found.",
            detail: res.Detail),
        LearningError.DailyGoalExceeded => Problem(
            statusCode: StatusCodes.Status400BadRequest,
            type: "daily-new-goal-exceeded",
            title: "Requested new Kanji cards exceed the daily new card goal.",
            detail: res.Detail),
        _ => Problem(
            statusCode: StatusCodes.Status400BadRequest,
            type: "validation-error",
            title: "Invalid start-learning request.",
            detail: res.Detail)
    };
}
