using Renmei.Application.Common;

namespace Renmei.Application.Features.Auditing;

public interface IAuditLogQueryService
{
    Task<PagedResult<AuditLogDto>> ListAsync(ListAuditLogsRequest request, CancellationToken ct);
}
