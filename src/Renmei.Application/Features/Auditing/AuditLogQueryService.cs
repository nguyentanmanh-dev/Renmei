using Microsoft.EntityFrameworkCore;
using Renmei.Application.Abstractions;
using Renmei.Application.Common;

namespace Renmei.Application.Features.Auditing;

public sealed class AuditLogQueryService(IApplicationDbContext db) : IAuditLogQueryService
{
    public async Task<PagedResult<AuditLogDto>> ListAsync(ListAuditLogsRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);

        var query = db.AuditLogs.AsNoTracking();

        if (request.ActorUserId is { } actorUserId)
        {
            query = query.Where(a => a.ActorUserId == actorUserId);
        }

        if (!string.IsNullOrWhiteSpace(request.EntityType))
        {
            var entityType = request.EntityType.Trim();
            query = query.Where(a => a.EntityType == entityType);
        }

        var total = await query.CountAsync(ct);

        var items = await query
            .OrderByDescending(a => a.CreatedAt)
            .ThenByDescending(a => a.Id)
            .Skip((request.Page - 1) * request.PageSize)
            .Take(request.PageSize)
            .Select(a => new AuditLogDto(
                a.Id,
                a.ActorUserId,
                a.Action,
                a.EntityType,
                a.EntityId,
                a.DetailsJson,
                a.IpAddress,
                a.CreatedAt))
            .ToListAsync(ct);

        return new PagedResult<AuditLogDto>(items, request.Page, request.PageSize, total);
    }
}
