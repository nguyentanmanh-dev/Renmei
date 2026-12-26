using System.Globalization;

namespace Renmei.AdminWeb.Kanji;

public sealed class AdminKanjiManagementState(IAdminKanjiClient kanjiClient)
{
    private List<AdminKanjiSummaryItemDto> _items = [];

    public IReadOnlyList<AdminKanjiSummaryItemDto> Items => _items;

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

    public void ClearError()
    {
        ErrorMessage = null;
        ErrorCode = null;
    }

    private void SetError(string? code, string message)
    {
        ErrorCode = code;
        ErrorMessage = message;
    }
}
