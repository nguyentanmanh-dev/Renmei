using System.ComponentModel.DataAnnotations;

namespace Renmei.Application.Features.Auditing;

public sealed class ListAuditLogsRequest
{
    public Guid? ActorUserId { get; init; }

    [StringLength(100)]
    public string? EntityType { get; init; }

    [Range(1, int.MaxValue)]
    public int Page { get; init; } = 1;

    [Range(1, 100)]
    public int PageSize { get; init; } = 20;
}

public sealed record AuditLogDto(
    long Id,
    Guid? ActorUserId,
    string Action,
    string EntityType,
    string EntityId,
    string? DetailsJson,
    string? IpAddress,
    DateTime CreatedAt);
