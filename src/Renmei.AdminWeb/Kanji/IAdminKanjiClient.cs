namespace Renmei.AdminWeb.Kanji;

public interface IAdminKanjiClient
{
    Task<AdminKanjiOperationResult<AdminPagedKanjiDto>> ListKanjiAsync(
        AdminKanjiQuery query,
        CancellationToken ct = default);

    Task<AdminKanjiOperationResult<AdminKanjiDetailWithETagDto>> GetKanjiDetailAsync(
        int id,
        CancellationToken ct = default);

    Task<AdminKanjiOperationResult<AdminKanjiDetailWithETagDto>> CreateKanjiAsync(
        ApiSaveKanjiRequest request,
        CancellationToken ct = default);

    Task<AdminKanjiOperationResult<AdminKanjiDetailWithETagDto>> UpdateKanjiAsync(
        int id,
        string eTag,
        ApiSaveKanjiRequest request,
        CancellationToken ct = default);

    Task<AdminKanjiOperationResult<AdminKanjiDetailWithETagDto>> SubmitReviewAsync(
        int id,
        string eTag,
        CancellationToken ct = default);

    Task<AdminKanjiOperationResult<AdminKanjiDetailWithETagDto>> ReturnToDraftAsync(
        int id,
        string eTag,
        string? reason = null,
        CancellationToken ct = default);

    Task<AdminKanjiOperationResult<AdminKanjiDetailWithETagDto>> PublishKanjiAsync(
        int id,
        string eTag,
        CancellationToken ct = default);

    Task<AdminKanjiOperationResult<AdminKanjiDetailWithETagDto>> ArchiveKanjiAsync(
        int id,
        string eTag,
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
