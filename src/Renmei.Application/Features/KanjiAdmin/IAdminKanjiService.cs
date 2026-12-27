using Renmei.Application.Common;

namespace Renmei.Application.Features.KanjiAdmin;

public interface IAdminKanjiService
{
    Task<PagedResult<AdminKanjiSummaryDto>> ListAsync(ListAdminKanjiRequest request, CancellationToken ct);
    Task<KanjiAdminDetailDto?> GetDetailAsync(int id, CancellationToken ct);
    Task<KanjiResult<KanjiAdminDetailDto>> CreateAsync(SaveKanjiRequest request, CancellationToken ct);
    Task<KanjiResult<KanjiAdminDetailDto>> UpdateAsync(int id, byte[] expectedVersion, SaveKanjiRequest request, CancellationToken ct);
    Task<KanjiResult<KanjiAdminDetailDto>> SubmitReviewAsync(int id, byte[] expectedVersion, CancellationToken ct);
    Task<KanjiResult<KanjiAdminDetailDto>> ReturnToDraftAsync(int id, byte[] expectedVersion, string? reason, CancellationToken ct);
    Task<KanjiResult<KanjiAdminDetailDto>> PublishAsync(int id, byte[] expectedVersion, CancellationToken ct);
    Task<KanjiResult<KanjiAdminDetailDto>> ArchiveAsync(int id, byte[] expectedVersion, CancellationToken ct);
    Task<IReadOnlyList<KanjiRevisionDto>?> ListRevisionsAsync(int id, CancellationToken ct);
    Task<KanjiRevisionDto?> GetRevisionAsync(int id, int version, CancellationToken ct);
    Task<KanjiResult<KanjiAdminDetailDto>> RollbackToRevisionAsync(
        int id,
        int targetVersion,
        byte[] expectedVersion,
        string? reason,
        CancellationToken ct);
}
