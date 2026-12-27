namespace Renmei.AdminWeb.Kanji;

public interface IAdminKanjiClient
{
    Task<AdminKanjiOperationResult<AdminPagedKanjiDto>> ListKanjiAsync(
        AdminKanjiQuery query,
        CancellationToken ct = default);

    Task<AdminKanjiOperationResult<AdminKanjiDetailWithETagDto>> GetKanjiDetailAsync(
        int id,
        CancellationToken ct = default);

    Task<AdminKanjiOperationResult<IReadOnlyList<AdminKanjiRevisionItemDto>>> ListRevisionsAsync(
        int id,
        CancellationToken ct = default);

    Task<AdminKanjiOperationResult<AdminKanjiDetailWithETagDto>> RollbackRevisionAsync(
        int id,
        int targetVersion,
        string eTag,
        string? reason = null,
        CancellationToken ct = default);
}
