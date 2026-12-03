using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Renmei.Application.Common;
using Renmei.Application.Features.Auditing;
using Renmei.WebApi.Common;

namespace Renmei.WebApi.Controllers;

[ApiController]
[Route("api/v1/admin/audit-logs")]
[Authorize(Policy = AuthorizationPolicies.AdminOnly)]
[ProducesResponseType(StatusCodes.Status401Unauthorized)]
[ProducesResponseType(StatusCodes.Status403Forbidden)]
public sealed class AdminAuditLogController(IAuditLogQueryService service) : ControllerBase
{
    [HttpGet(Name = "adminListAuditLogs")]
    [ProducesResponseType<PagedResult<AuditLogDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<PagedResult<AuditLogDto>>> List(
        [FromQuery] ListAuditLogsRequest request,
        CancellationToken ct)
        => Ok(await service.ListAsync(request, ct));
}
