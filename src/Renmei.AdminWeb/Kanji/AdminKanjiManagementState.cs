using System.Globalization;

namespace Renmei.AdminWeb.Kanji;

public sealed class AdminKanjiManagementState(IAdminKanjiClient kanjiClient)
{
    private List<AdminKanjiSummaryItemDto> _items = [];
    private List<AdminKanjiRevisionItemDto> _revisions = [];

    public IReadOnlyList<AdminKanjiSummaryItemDto> Items => _items;

    public IReadOnlyList<AdminKanjiRevisionItemDto> Revisions => _revisions;

    public AdminKanjiSummaryItemDto? SelectedKanji { get; private set; }

    public string? SelectedKanjiETag { get; private set; }

    public AdminKanjiRevisionItemDto? PendingRollbackRevision { get; private set; }

    public string RollbackReason { get; set; } = string.Empty;

    public bool IsLoadingRevisions { get; private set; }

    public bool IsRollingBack { get; private set; }

    public string? SuccessMessage { get; private set; }

    public int Page { get; private set; } = 1;

    public int PageSize { get; set; } = 20;

    public int TotalItems { get; private set; }

    public int TotalPages { get; private set; }

    public string SearchText { get; set; } = string.Empty;

    public string LevelFilter { get; set; } = string.Empty;

    public string StatusFilter { get; set; } = string.Empty;

    public int? AppliedLevel { get; private set; }

    public string? AppliedStatus { get; private set; }

    public string? AppliedSearchText { get; private set; }

    public bool IsLoading { get; private set; }

    public bool HasLoadedOnce { get; private set; }

    public string? ErrorMessage { get; private set; }

    public string? ErrorCode { get; private set; }

    public bool HasPreviousPage => Page > 1;

    public bool HasNextPage => TotalPages > 0 && Page < TotalPages;

    public bool HasActiveFilters
        => AppliedLevel.HasValue
           || !string.IsNullOrWhiteSpace(AppliedStatus)
           || !string.IsNullOrWhiteSpace(AppliedSearchText);

    public async Task InitializeAsync(
        string? initialLevel = null,
        string? initialStatus = null,
        string? initialQuery = null,
        int? initialPage = null,
        CancellationToken ct = default)
    {
        if (AdminJlptLevels.TryParseFilter(initialLevel, out var parsedLevel) && parsedLevel.HasValue)
        {
            LevelFilter = parsedLevel.Value.ToString(CultureInfo.InvariantCulture);
        }
        else if (!string.IsNullOrWhiteSpace(initialLevel))
        {
            LevelFilter = string.Empty;
        }

        var normalizedStatus = AdminKanjiStatuses.TryNormalize(initialStatus);
        if (normalizedStatus is not null)
        {
            StatusFilter = normalizedStatus;
        }
        else if (!string.IsNullOrWhiteSpace(initialStatus))
        {
            StatusFilter = string.Empty;
        }

        if (!string.IsNullOrWhiteSpace(initialQuery))
        {
            var trimmed = initialQuery.Trim();
            SearchText = trimmed.Length <= AdminKanjiQuery.MaxSearchLength
                ? trimmed
                : trimmed[..AdminKanjiQuery.MaxSearchLength];
        }

        var targetPage = initialPage is > 0 ? initialPage.Value : 1;
        await LoadPageAsync(targetPage, ct);
    }

    public async Task LoadPageAsync(int page = 1, CancellationToken ct = default)
    {
        var normalizedPage = Math.Max(1, page);
        var normalizedPageSize = PageSize is < 1 or > 100 ? 20 : PageSize;
        PageSize = normalizedPageSize;

        if (!AdminJlptLevels.TryParseFilter(LevelFilter, out var parsedLevel))
        {
            SetError("invalid-jlpt-level", "Cấp độ JLPT lọc không hợp lệ (chỉ hỗ trợ N5 đến N1).");
            return;
        }

        string? canonicalStatus = null;
        if (!string.IsNullOrWhiteSpace(StatusFilter))
        {
            canonicalStatus = AdminKanjiStatuses.TryNormalize(StatusFilter);
            if (canonicalStatus is null)
            {
                SetError("invalid-kanji-status", "Trạng thái Kanji lọc không hợp lệ.");
                return;
            }
        }

        var trimmedSearch = string.IsNullOrWhiteSpace(SearchText) ? null : SearchText.Trim();
        if (trimmedSearch is not null && trimmedSearch.Length > AdminKanjiQuery.MaxSearchLength)
        {
            SetError(
                "search-query-too-long",
                $"Từ khóa tìm kiếm không được vượt quá {AdminKanjiQuery.MaxSearchLength} ký tự.");
            return;
        }

        IsLoading = true;
        ClearError();

        try
        {
            var query = new AdminKanjiQuery(
                Page: normalizedPage,
                PageSize: normalizedPageSize,
                Level: parsedLevel,
                Status: canonicalStatus,
                Q: trimmedSearch);

            var res = await kanjiClient.ListKanjiAsync(query, ct);
            HasLoadedOnce = true;

            if (!res.IsSuccess || res.Value is null)
            {
                SetError(res.ErrorCode, res.ErrorMessage ?? "Không thể tải danh sách Kanji.");
                return;
            }

            _items = res.Value.Items.ToList();
            Page = res.Value.Page;
            PageSize = res.Value.PageSize;
            TotalItems = res.Value.TotalItems;
            TotalPages = res.Value.EffectiveTotalPages;

            AppliedLevel = parsedLevel;
            AppliedStatus = canonicalStatus;
            AppliedSearchText = trimmedSearch;
        }
        finally
        {
            IsLoading = false;
        }
    }

    public Task ApplyFiltersAsync(CancellationToken ct = default)
    {
        ClearError();
        return LoadPageAsync(1, ct);
    }

    public Task FilterByStatusQuickAsync(string? status, CancellationToken ct = default)
    {
        StatusFilter = AdminKanjiStatuses.TryNormalize(status) ?? string.Empty;
        ClearError();
        return LoadPageAsync(1, ct);
    }

    public Task ResetFiltersAsync(CancellationToken ct = default)
    {
        SearchText = string.Empty;
        LevelFilter = string.Empty;
        StatusFilter = string.Empty;
        ClearError();
        return LoadPageAsync(1, ct);
    }

    public async Task OpenRevisionsAsync(AdminKanjiSummaryItemDto kanji, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(kanji);

        SelectedKanji = kanji;
        SelectedKanjiETag = null;
        PendingRollbackRevision = null;
        RollbackReason = string.Empty;
        _revisions = [];
        ClearAlerts();
        IsLoadingRevisions = true;

        try
        {
            var detailTask = kanjiClient.GetKanjiDetailAsync(kanji.Id, ct);
            var revisionsTask = kanjiClient.ListRevisionsAsync(kanji.Id, ct);
            await Task.WhenAll(detailTask, revisionsTask);

            var detailRes = await detailTask;
            if (!detailRes.IsSuccess || detailRes.Value is null)
            {
                SetError(detailRes.ErrorCode, detailRes.ErrorMessage ?? "Không thể tải chi tiết Kanji.");
                return;
            }

            SelectedKanjiETag = detailRes.Value.ETag;
            var refreshedSummary = detailRes.Value.Detail.ToSummaryItem();
            SelectedKanji = refreshedSummary;
            ReplaceItemInList(refreshedSummary);

            var revRes = await revisionsTask;
            if (!revRes.IsSuccess || revRes.Value is null)
            {
                SetError(revRes.ErrorCode, revRes.ErrorMessage ?? "Không thể tải lịch sử phiên bản Kanji.");
                return;
            }

            _revisions = revRes.Value.OrderByDescending(r => r.Version).ToList();
        }
        finally
        {
            IsLoadingRevisions = false;
        }
    }

    public void CloseRevisions()
    {
        SelectedKanji = null;
        SelectedKanjiETag = null;
        PendingRollbackRevision = null;
        RollbackReason = string.Empty;
        _revisions = [];
    }

    public void OpenRollbackConfirmation(AdminKanjiRevisionItemDto revision)
    {
        ArgumentNullException.ThrowIfNull(revision);
        ClearAlerts();

        if (SelectedKanji is null)
        {
            return;
        }

        if (SelectedKanji.IsArchived)
        {
            SetError("kanji-not-editable", "Chữ Kanji đang ở trạng thái Archived nên không thể khôi phục.");
            return;
        }

        PendingRollbackRevision = revision;
        RollbackReason = string.Empty;
    }

    public void CancelRollbackConfirmation()
    {
        PendingRollbackRevision = null;
        RollbackReason = string.Empty;
    }

    public async Task ConfirmRollbackAsync(CancellationToken ct = default)
    {
        if (SelectedKanji is not { } targetKanji
            || PendingRollbackRevision is not { } revision
            || IsRollingBack)
        {
            return;
        }

        ClearAlerts();

        if (string.IsNullOrWhiteSpace(SelectedKanjiETag))
        {
            SetError("precondition-required", "Thiếu ETag đồng thời (If-Match). Vui lòng tải lại lịch sử phiên bản.");
            return;
        }

        IsRollingBack = true;
        try
        {
            var priorVersion = targetKanji.Version;
            var res = await kanjiClient.RollbackRevisionAsync(
                targetKanji.Id,
                revision.Version,
                SelectedKanjiETag,
                RollbackReason,
                ct);

            if (!res.IsSuccess || res.Value is null)
            {
                SetError(res.ErrorCode, res.ErrorMessage ?? "Không thể khôi phục phiên bản Kanji.");
                return;
            }

            PendingRollbackRevision = null;
            RollbackReason = string.Empty;

            SelectedKanjiETag = res.Value.ETag;
            var updatedSummary = res.Value.Detail.ToSummaryItem();
            SelectedKanji = updatedSummary;
            ReplaceItemInList(updatedSummary);

            var revReload = await kanjiClient.ListRevisionsAsync(targetKanji.Id, ct);
            if (revReload.IsSuccess && revReload.Value is not null)
            {
                _revisions = revReload.Value.OrderByDescending(r => r.Version).ToList();
            }

            SuccessMessage =
                $"Đã khôi phục chữ {updatedSummary.Character} về nội dung bản v{revision.Version} " +
                $"(tự lưu bản chụp v{priorVersion} vào KanjiRevisions và tăng lên phiên bản mới {updatedSummary.VersionLabel}).";
        }
        finally
        {
            IsRollingBack = false;
        }
    }

    public void ClearAlerts()
    {
        ClearError();
        SuccessMessage = null;
    }

    public void ClearError()
    {
        ErrorMessage = null;
        ErrorCode = null;
    }

    private void SetError(string? code, string message)
    {
        ErrorCode = code;
        ErrorMessage = message;
        SuccessMessage = null;
    }

    private void ReplaceItemInList(AdminKanjiSummaryItemDto updated)
    {
        var idx = _items.FindIndex(k => k.Id == updated.Id);
        if (idx >= 0)
        {
            _items[idx] = updated;
        }
    }
}
