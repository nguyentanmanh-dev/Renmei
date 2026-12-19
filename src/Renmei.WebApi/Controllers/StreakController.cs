using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Renmei.Application.Features.Learning;
using Renmei.Application.Features.Stats;

namespace Renmei.WebApi.Controllers;

[ApiController]
[Route("api/v1/streak")]
[Authorize]
[ProducesResponseType(StatusCodes.Status401Unauthorized)]
public sealed class StreakController(IStreakService service) : ControllerBase
{
    [HttpGet(Name = "getStreak")]
    [ProducesResponseType<StreakStatusDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<StreakStatusDto>> GetStreak(CancellationToken ct)
    {
        var res = await service.GetStreakAsync(ct);
        if (res.IsSuccess)
        {
            return Ok(res.Value);
        }

        return res.Error switch
        {
            StatsError.Unauthorized => Problem(
                statusCode: StatusCodes.Status401Unauthorized,
                type: "auth-unauthorized",
                title: "Authenticated active user account is required.",
                detail: res.Detail),
            _ => Problem(
                statusCode: StatusCodes.Status400BadRequest,
                type: "validation-error",
                title: "Unable to resolve study streak status.",
                detail: res.Detail)
        };
    }
}
