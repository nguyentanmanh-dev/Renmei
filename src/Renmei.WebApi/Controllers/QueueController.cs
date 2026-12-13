using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Renmei.Application.Features.Learning;

namespace Renmei.WebApi.Controllers;

[ApiController]
[Route("api/v1/queue")]
[Authorize]
[ProducesResponseType(StatusCodes.Status401Unauthorized)]
public sealed class QueueController(IDailyQueueService service) : ControllerBase
{
    [HttpGet("today", Name = "getDailyQueue")]
    [ProducesResponseType<DailyQueueDto>(StatusCodes.Status200OK)]
    public async Task<ActionResult<DailyQueueDto>> GetTodayQueue(CancellationToken ct)
    {
        var res = await service.GetTodayQueueAsync(ct);
        if (res.IsSuccess)
        {
            return Ok(res.Value);
        }

        return res.Error switch
        {
            LearningError.Unauthorized => Problem(
                statusCode: StatusCodes.Status401Unauthorized,
                type: "auth-unauthorized",
                title: "Authenticated active user account is required.",
                detail: res.Detail),
            _ => Problem(
                statusCode: StatusCodes.Status400BadRequest,
                type: "validation-error",
                title: "Unable to resolve daily queue.",
                detail: res.Detail)
        };
    }
}
