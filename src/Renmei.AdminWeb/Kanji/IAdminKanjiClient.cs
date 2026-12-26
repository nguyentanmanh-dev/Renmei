namespace Renmei.AdminWeb.Kanji;

public interface IAdminKanjiClient
{
    Task<AdminKanjiOperationResult<AdminPagedKanjiDto>> ListKanjiAsync(
        AdminKanjiQuery query,
        CancellationToken ct = default);
}
