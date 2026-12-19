using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Renmei.Application.Features.Stats;

namespace Renmei.WebApi.Controllers;

[ApiController]
[Route("api/v1/stats")]
[Authorize]
[ProducesResponseType(StatusCodes.Status401Unauthorized)]
public sealed class StatsController(IStatsService service) : ControllerBase
{
    [HttpGet("summary", Name = "getStatsSummary")]
    [ProducesResponseType<StatsSummaryDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<StatsSummaryDto>> GetStatsSummary(CancellationToken ct)
    {
        var res = await service.GetSummaryAsync(ct);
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
                title: "Unable to resolve learning statistics summary.",
                detail: res.Detail)
        };
    }
}
