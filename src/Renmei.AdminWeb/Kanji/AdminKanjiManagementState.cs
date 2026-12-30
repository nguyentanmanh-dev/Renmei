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

    public AdminKanjiEditFormDraft? EditDraft { get; private set; }

    public bool IsLoadingEditor { get; private set; }

    public bool IsSavingKanji { get; private set; }

    public bool IsTransitioningStatus { get; private set; }

    public bool ShowReturnDraftDialog { get; private set; }

    public string ReturnDraftReason { get; set; } = string.Empty;

    public bool ShowArchiveConfirmation { get; private set; }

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

        CloseEditForm();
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

    public void OpenCreateForm()
    {
        CloseRevisions();
        ResetWorkflowDialogs();
        ClearAlerts();
        EditDraft = AdminKanjiEditFormDraft.CreateNewDraft();
    }

    public Task OpenEditFormAsync(AdminKanjiSummaryItemDto kanji, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(kanji);
        return OpenEditFormAsync(kanji.Id, ct);
    }

    public async Task OpenEditFormAsync(int kanjiId, CancellationToken ct = default)
    {
        if (kanjiId <= 0)
        {
            SetError("invalid-kanji-id", "Mã Kanji không hợp lệ.");
            return;
        }

        CloseRevisions();
        ResetWorkflowDialogs();
        ClearAlerts();
        EditDraft = null;
        IsLoadingEditor = true;

        try
        {
            var res = await kanjiClient.GetKanjiDetailAsync(kanjiId, ct);
            if (!res.IsSuccess || res.Value is null)
            {
                SetError(res.ErrorCode, res.ErrorMessage ?? "Không thể tải chi tiết Kanji để biên tập.");
                return;
            }

            EditDraft = AdminKanjiEditFormDraft.FromDetail(res.Value.Detail, res.Value.ETag);
            ReplaceItemInList(res.Value.Detail.ToSummaryItem());
        }
        finally
        {
            IsLoadingEditor = false;
        }
    }

    public Task ReloadCurrentEditFormAsync(CancellationToken ct = default)
        => EditDraft?.Id is { } id
            ? OpenEditFormAsync(id, ct)
            : Task.CompletedTask;

    public void CloseEditForm()
    {
        EditDraft = null;
        ResetWorkflowDialogs();
    }

    public async Task SaveEditFormAsync(CancellationToken ct = default)
    {
        if (EditDraft is not { } draft || IsSavingKanji || IsTransitioningStatus)
        {
            return;
        }

        ClearAlerts();

        if (!draft.TryValidateForSave(out var errorCode, out var errorMessage))
        {
            SetError(errorCode, errorMessage!);
            return;
        }

        if (!draft.IsCreateMode && string.IsNullOrWhiteSpace(draft.ETag))
        {
            SetError("precondition-required", "Thiếu ETag đồng thời (If-Match). Vui lòng tải lại biểu mẫu Kanji.");
            return;
        }

        IsSavingKanji = true;
        try
        {
            var request = draft.ToApiSaveRequest();

            if (draft.IsCreateMode)
            {
                var createRes = await kanjiClient.CreateKanjiAsync(request, ct);
                if (!createRes.IsSuccess || createRes.Value is null)
                {
                    SetError(createRes.ErrorCode, createRes.ErrorMessage ?? "Không thể tạo chữ Kanji nháp mới.");
                    return;
                }

                ResetWorkflowDialogs();
                draft.ApplySavedDetail(createRes.Value.Detail, createRes.Value.ETag);
                PrependOrReplaceItemInList(createRes.Value.Detail.ToSummaryItem());
                SuccessMessage =
                    $"Đã tạo mới chữ Kanji {createRes.Value.Detail.Character} ở trạng thái {createRes.Value.Detail.Status} ({draft.VersionLabel}).";
                return;
            }

            var priorVersion = draft.Version;
            var wasPublished = draft.IsPublished;

            var updateRes = await kanjiClient.UpdateKanjiAsync(draft.Id!.Value, draft.ETag, request, ct);
            if (!updateRes.IsSuccess || updateRes.Value is null)
            {
                SetError(updateRes.ErrorCode, updateRes.ErrorMessage ?? "Không thể lưu cập nhật nội dung Kanji.");
                return;
            }

            ResetWorkflowDialogs();
            draft.ApplySavedDetail(updateRes.Value.Detail, updateRes.Value.ETag);
            ReplaceItemInList(updateRes.Value.Detail.ToSummaryItem());

            SuccessMessage = wasPublished && updateRes.Value.Detail.Version > priorVersion
                ? $"Đã lưu cập nhật chữ {updateRes.Value.Detail.Character} (đang Published: tự lưu bản chụp v{priorVersion} vào KanjiRevisions và nâng lên {draft.VersionLabel})."
                : $"Đã lưu cập nhật nội dung chữ {updateRes.Value.Detail.Character} ({updateRes.Value.Detail.Status}, {draft.VersionLabel}).";
        }
        finally
        {
            IsSavingKanji = false;
        }
    }

    public async Task SubmitForReviewAsync(CancellationToken ct = default)
    {
        if (EditDraft is not { } draft || IsSavingKanji || IsTransitioningStatus)
        {
            return;
        }

        ClearAlerts();

        if (draft.IsCreateMode || !draft.Id.HasValue)
        {
            SetError("kanji-not-created", "Vui lòng lưu bản nháp Kanji mới trước khi gửi duyệt.");
            return;
        }

        if (!draft.IsDraft)
        {
            SetError(
                "kanji-invalid-status-transition",
                $"Chỉ chữ Kanji ở trạng thái Draft mới có thể gửi duyệt sang InReview (hiện tại: {draft.Status}).");
            return;
        }

        if (!draft.IsReadyForReview)
        {
            var missing = string.Join(", ", draft.GetMissingReviewItemsVi());
            SetError(
                "kanji-incomplete-content",
                $"Chưa đủ nội dung tối thiểu để gửi duyệt sang InReview (đang thiếu: {missing}).");
            return;
        }

        if (string.IsNullOrWhiteSpace(draft.ETag))
        {
            SetError("precondition-required", "Thiếu ETag đồng thời (If-Match). Vui lòng tải lại biểu mẫu Kanji.");
            return;
        }

        IsTransitioningStatus = true;
        try
        {
            if (!await FlushPendingEditsBeforeTransitionAsync(draft, ct))
            {
                return;
            }

            var res = await kanjiClient.SubmitReviewAsync(draft.Id.Value, draft.ETag, ct);
            if (!res.IsSuccess || res.Value is null)
            {
                SetError(res.ErrorCode, res.ErrorMessage ?? "Không thể chuyển chữ Kanji sang trạng thái InReview.");
                return;
            }

            ResetWorkflowDialogs();
            draft.ApplySavedDetail(res.Value.Detail, res.Value.ETag);
            ReplaceItemInList(res.Value.Detail.ToSummaryItem());
            SuccessMessage = $"Đã chuyển trạng thái chữ {res.Value.Detail.Character} từ Draft sang InReview (Chờ duyệt).";
        }
        finally
        {
            IsTransitioningStatus = false;
        }
    }

    public void OpenReturnToDraftDialog()
    {
        ClearAlerts();

        if (EditDraft is not { } draft || draft.IsCreateMode)
        {
            return;
        }

        if (!draft.IsInReview)
        {
            SetError(
                "kanji-invalid-status-transition",
                $"Chỉ chữ Kanji ở trạng thái InReview mới có thể trả về Draft (hiện tại: {draft.Status}).");
            return;
        }

        ShowArchiveConfirmation = false;
        ShowReturnDraftDialog = true;
        ReturnDraftReason = string.Empty;
    }

    public void CancelReturnToDraftDialog()
    {
        ShowReturnDraftDialog = false;
        ReturnDraftReason = string.Empty;
    }

    public async Task ConfirmReturnToDraftAsync(CancellationToken ct = default)
    {
        if (EditDraft is not { Id: { } kanjiId } draft || IsSavingKanji || IsTransitioningStatus)
        {
            return;
        }

        ClearAlerts();

        if (!draft.IsInReview)
        {
            SetError(
                "kanji-invalid-status-transition",
                $"Chỉ chữ Kanji ở trạng thái InReview mới có thể trả về Draft (hiện tại: {draft.Status}).");
            return;
        }

        if (!string.IsNullOrWhiteSpace(ReturnDraftReason) && ReturnDraftReason.Trim().Length > 500)
        {
            SetError("invalid-return-draft-reason", "Lý do trả về bản nháp không được vượt quá 500 ký tự.");
            return;
        }

        if (string.IsNullOrWhiteSpace(draft.ETag))
        {
            SetError("precondition-required", "Thiếu ETag đồng thời (If-Match). Vui lòng tải lại biểu mẫu Kanji.");
            return;
        }

        IsTransitioningStatus = true;
        try
        {
            var res = await kanjiClient.ReturnToDraftAsync(kanjiId, draft.ETag, ReturnDraftReason, ct);
            if (!res.IsSuccess || res.Value is null)
            {
                SetError(res.ErrorCode, res.ErrorMessage ?? "Không thể trả chữ Kanji về trạng thái Draft.");
                return;
            }

            ResetWorkflowDialogs();
            draft.ApplySavedDetail(res.Value.Detail, res.Value.ETag);
            ReplaceItemInList(res.Value.Detail.ToSummaryItem());
            SuccessMessage = $"Đã trả chữ {res.Value.Detail.Character} từ InReview về trạng thái Draft (Bản nháp).";
        }
        finally
        {
            IsTransitioningStatus = false;
        }
    }

    public async Task PublishCurrentKanjiAsync(CancellationToken ct = default)
    {
        if (EditDraft is not { } draft || IsSavingKanji || IsTransitioningStatus)
        {
            return;
        }

        ClearAlerts();

        if (draft.IsCreateMode || !draft.Id.HasValue)
        {
            SetError("kanji-not-created", "Vui lòng lưu bản nháp Kanji mới và gửi duyệt trước khi xuất bản.");
            return;
        }

        if (!draft.IsInReview)
        {
            SetError(
                "kanji-invalid-status-transition",
                $"Chỉ chữ Kanji ở trạng thái InReview mới có thể chuyển sang Published (hiện tại: {draft.Status}).");
            return;
        }

        if (!draft.IsReadyForPublish)
        {
            var missing = string.Join(", ", draft.GetMissingPublishItemsVi());
            SetError(
                "kanji-incomplete-content",
                $"Chưa đủ điều kiện xuất bản theo FR-005 AC-01 (đang thiếu: {missing}). Chữ thiếu media phải giữ ở Draft hoặc InReview.");
            return;
        }

        if (string.IsNullOrWhiteSpace(draft.ETag))
        {
            SetError("precondition-required", "Thiếu ETag đồng thời (If-Match). Vui lòng tải lại biểu mẫu Kanji.");
            return;
        }

        IsTransitioningStatus = true;
        try
        {
            if (!await FlushPendingEditsBeforeTransitionAsync(draft, ct))
            {
                return;
            }

            var res = await kanjiClient.PublishKanjiAsync(draft.Id.Value, draft.ETag, ct);
            if (!res.IsSuccess || res.Value is null)
            {
                SetError(res.ErrorCode, res.ErrorMessage ?? "Không thể xuất bản chữ Kanji sang Published.");
                return;
            }

            ResetWorkflowDialogs();
            draft.ApplySavedDetail(res.Value.Detail, res.Value.ETag);
            ReplaceItemInList(res.Value.Detail.ToSummaryItem());
            SuccessMessage =
                $"Đã xuất bản chữ {res.Value.Detail.Character} sang trạng thái Published ({draft.VersionLabel}) — sẵn sàng mở khóa cho người học.";
        }
        finally
        {
            IsTransitioningStatus = false;
        }
    }

    public void OpenArchiveConfirmation()
    {
        ClearAlerts();

        if (EditDraft is not { } draft || draft.IsCreateMode || draft.IsArchived)
        {
            return;
        }

        ShowReturnDraftDialog = false;
        ReturnDraftReason = string.Empty;
        ShowArchiveConfirmation = true;
    }

    public void CancelArchiveConfirmation()
    {
        ShowArchiveConfirmation = false;
    }

    public async Task ConfirmArchiveAsync(CancellationToken ct = default)
    {
        if (EditDraft is not { Id: { } kanjiId } draft || IsSavingKanji || IsTransitioningStatus)
        {
            return;
        }

        ClearAlerts();

        if (draft.IsArchived)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(draft.ETag))
        {
            SetError("precondition-required", "Thiếu ETag đồng thời (If-Match). Vui lòng tải lại biểu mẫu Kanji.");
            return;
        }

        IsTransitioningStatus = true;
        try
        {
            var res = await kanjiClient.ArchiveKanjiAsync(kanjiId, draft.ETag, ct);
            if (!res.IsSuccess || res.Value is null)
            {
                SetError(res.ErrorCode, res.ErrorMessage ?? "Không thể lưu trữ chữ Kanji.");
                return;
            }

            ResetWorkflowDialogs();
            draft.ApplySavedDetail(res.Value.Detail, res.Value.ETag);
            ReplaceItemInList(res.Value.Detail.ToSummaryItem());
            SuccessMessage = $"Đã chuyển chữ {res.Value.Detail.Character} sang trạng thái Archived (Lưu trữ).";
        }
        finally
        {
            IsTransitioningStatus = false;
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

    private async Task<bool> FlushPendingEditsBeforeTransitionAsync(
        AdminKanjiEditFormDraft draft,
        CancellationToken ct)
    {
        if (!draft.HasUnsavedChanges)
        {
            return true;
        }

        if (!draft.TryValidateForSave(out var errorCode, out var errorMessage))
        {
            SetError(errorCode, errorMessage!);
            return false;
        }

        var saveRes = await kanjiClient.UpdateKanjiAsync(draft.Id!.Value, draft.ETag, draft.ToApiSaveRequest(), ct);
        if (!saveRes.IsSuccess || saveRes.Value is null)
        {
            SetError(saveRes.ErrorCode, saveRes.ErrorMessage ?? "Không thể lưu các thay đổi chưa lưu trước khi chuyển trạng thái.");
            return false;
        }

        draft.ApplySavedDetail(saveRes.Value.Detail, saveRes.Value.ETag);
        ReplaceItemInList(saveRes.Value.Detail.ToSummaryItem());
        return true;
    }

    private void ResetWorkflowDialogs()
    {
        ShowReturnDraftDialog = false;
        ReturnDraftReason = string.Empty;
        ShowArchiveConfirmation = false;
    }

    private void SetError(string? code, string message)
    {
        ErrorCode = code;
        ErrorMessage = message;
        SuccessMessage = null;
    }

    private void PrependOrReplaceItemInList(AdminKanjiSummaryItemDto item)
    {
        var idx = _items.FindIndex(k => k.Id == item.Id);
        if (idx >= 0)
        {
            _items[idx] = item;
            return;
        }

        _items.Insert(0, item);
        TotalItems++;
        TotalPages = PageSize <= 0 ? 1 : Math.Max(1, (int)Math.Ceiling(TotalItems / (double)PageSize));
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
