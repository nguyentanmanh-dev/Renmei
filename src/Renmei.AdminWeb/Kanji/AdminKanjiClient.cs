using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Renmei.AdminWeb.Auth;
using Renmei.AdminWeb.Users;

namespace Renmei.AdminWeb.Kanji;

public sealed class AdminKanjiClient(
    IHttpClientFactory httpClientFactory,
    ILogger<AdminKanjiClient> logger) : IAdminKanjiClient
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<AdminKanjiOperationResult<AdminPagedKanjiDto>> ListKanjiAsync(
        AdminKanjiQuery query,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(query);

        if (query.Page < 1 || query.PageSize is < 1 or > 100)
        {
            return AdminKanjiOperationResult<AdminPagedKanjiDto>.Fail(
                AdminKanjiOperationError.ValidationFailed,
                "Tham số phân trang không hợp lệ (Page >= 1, PageSize từ 1 đến 100).",
                "invalid-pagination");
        }

        if (query.Level is { } level && !AdminJlptLevels.IsValid(level))
        {
            return AdminKanjiOperationResult<AdminPagedKanjiDto>.Fail(
                AdminKanjiOperationError.ValidationFailed,
                "Cấp độ JLPT chỉ hỗ trợ từ N5 (5) đến N1 (1).",
                "invalid-jlpt-level");
        }

        string? canonicalStatus = null;
        if (!string.IsNullOrWhiteSpace(query.Status))
        {
            canonicalStatus = AdminKanjiStatuses.TryNormalize(query.Status);
            if (canonicalStatus is null)
            {
                return AdminKanjiOperationResult<AdminPagedKanjiDto>.Fail(
                    AdminKanjiOperationError.ValidationFailed,
                    "Trạng thái lọc Kanji chỉ hỗ trợ Draft, InReview, Published hoặc Archived.",
                    "invalid-kanji-status");
            }
        }

        string? normalizedSearch = null;
        if (!string.IsNullOrWhiteSpace(query.Q))
        {
            normalizedSearch = query.Q.Trim();
            if (normalizedSearch.Length > AdminKanjiQuery.MaxSearchLength)
            {
                return AdminKanjiOperationResult<AdminPagedKanjiDto>.Fail(
                    AdminKanjiOperationError.ValidationFailed,
                    $"Từ khóa tìm kiếm không được vượt quá {AdminKanjiQuery.MaxSearchLength} ký tự.",
                    "search-query-too-long");
            }
        }

        var url = BuildListKanjiUrl(query.Page, query.PageSize, query.Level, canonicalStatus, normalizedSearch);
        var client = httpClientFactory.CreateClient(AdminBearerTokenHandler.AuthenticatedHttpClientName);

        HttpResponseMessage response;
        try
        {
            response = await client.GetAsync(url, ct);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            logger.LogWarning(ex, "Không thể tải danh sách Kanji từ {Url}.", url);
            return AdminKanjiOperationResult<AdminPagedKanjiDto>.Fail(
                AdminKanjiOperationError.ApiUnavailable,
                "Không thể kết nối tới máy chủ API để tải danh sách Kanji.",
                "api-unavailable");
        }

        using (response)
        {
            if (!response.IsSuccessStatusCode)
            {
                return await MapFailureResponseAsync<AdminPagedKanjiDto>(response, ct);
            }

            var page = await response.Content.ReadFromJsonAsync<AdminPagedKanjiDto>(JsonOptions, ct);
            if (page is null)
            {
                return AdminKanjiOperationResult<AdminPagedKanjiDto>.Fail(
                    AdminKanjiOperationError.ApiUnavailable,
                    "Dữ liệu danh sách Kanji trả về từ máy chủ không hợp lệ.",
                    "invalid-payload");
            }

            var normalizedPage = page with
            {
                Items = page.Items ?? [],
                TotalPages = page.EffectiveTotalPages
            };

            return AdminKanjiOperationResult<AdminPagedKanjiDto>.Success(normalizedPage);
        }
    }

    public async Task<AdminKanjiOperationResult<AdminKanjiDetailWithETagDto>> GetKanjiDetailAsync(
        int id,
        CancellationToken ct = default)
    {
        if (id <= 0)
        {
            return AdminKanjiOperationResult<AdminKanjiDetailWithETagDto>.Fail(
                AdminKanjiOperationError.ValidationFailed,
                "Mã Kanji không hợp lệ.",
                "invalid-kanji-id");
        }

        var url = string.Create(CultureInfo.InvariantCulture, $"/api/v1/admin/kanji/{id}");
        var client = httpClientFactory.CreateClient(AdminBearerTokenHandler.AuthenticatedHttpClientName);

        HttpResponseMessage response;
        try
        {
            response = await client.GetAsync(url, ct);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            logger.LogWarning(ex, "Không thể tải chi tiết Kanji từ {Url}.", url);
            return AdminKanjiOperationResult<AdminKanjiDetailWithETagDto>.Fail(
                AdminKanjiOperationError.ApiUnavailable,
                "Không thể kết nối tới máy chủ API để tải chi tiết Kanji.",
                "api-unavailable");
        }

        using (response)
        {
            if (!response.IsSuccessStatusCode)
            {
                return await MapFailureResponseAsync<AdminKanjiDetailWithETagDto>(response, ct);
            }

            var detail = await response.Content.ReadFromJsonAsync<AdminKanjiDetailDto>(JsonOptions, ct);
            if (detail is null)
            {
                return AdminKanjiOperationResult<AdminKanjiDetailWithETagDto>.Fail(
                    AdminKanjiOperationError.ApiUnavailable,
                    "Dữ liệu chi tiết Kanji trả về từ máy chủ không hợp lệ.",
                    "invalid-payload");
            }

            var eTag = response.Headers.ETag?.Tag ?? string.Empty;
            return AdminKanjiOperationResult<AdminKanjiDetailWithETagDto>.Success(
                new AdminKanjiDetailWithETagDto(detail, eTag));
        }
    }

    public Task<AdminKanjiOperationResult<AdminKanjiDetailWithETagDto>> CreateKanjiAsync(
        ApiSaveKanjiRequest request,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        return SendDetailMutationAsync(
            HttpMethod.Post,
            "/api/v1/admin/kanji",
            eTag: null,
            requireETag: false,
            content: JsonContent.Create(request, options: JsonOptions),
            actionDescription: "tạo bản nháp Kanji mới",
            ct);
    }

    public Task<AdminKanjiOperationResult<AdminKanjiDetailWithETagDto>> UpdateKanjiAsync(
        int id,
        string eTag,
        ApiSaveKanjiRequest request,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (id <= 0)
        {
            return Task.FromResult(AdminKanjiOperationResult<AdminKanjiDetailWithETagDto>.Fail(
                AdminKanjiOperationError.ValidationFailed,
                "Mã Kanji không hợp lệ.",
                "invalid-kanji-id"));
        }

        var url = string.Create(CultureInfo.InvariantCulture, $"/api/v1/admin/kanji/{id}");
        return SendDetailMutationAsync(
            HttpMethod.Put,
            url,
            eTag: eTag,
            requireETag: true,
            content: JsonContent.Create(request, options: JsonOptions),
            actionDescription: "cập nhật nội dung Kanji",
            ct);
    }

    public Task<AdminKanjiOperationResult<AdminKanjiDetailWithETagDto>> SubmitReviewAsync(
        int id,
        string eTag,
        CancellationToken ct = default)
    {
        if (id <= 0)
        {
            return Task.FromResult(AdminKanjiOperationResult<AdminKanjiDetailWithETagDto>.Fail(
                AdminKanjiOperationError.ValidationFailed,
                "Mã Kanji không hợp lệ.",
                "invalid-kanji-id"));
        }

        var url = string.Create(CultureInfo.InvariantCulture, $"/api/v1/admin/kanji/{id}/submit-review");
        return SendDetailMutationAsync(
            HttpMethod.Post,
            url,
            eTag: eTag,
            requireETag: true,
            content: null,
            actionDescription: "gửi duyệt Kanji (Draft → InReview)",
            ct);
    }

    public Task<AdminKanjiOperationResult<AdminKanjiDetailWithETagDto>> ReturnToDraftAsync(
        int id,
        string eTag,
        string? reason = null,
        CancellationToken ct = default)
    {
        if (id <= 0)
        {
            return Task.FromResult(AdminKanjiOperationResult<AdminKanjiDetailWithETagDto>.Fail(
                AdminKanjiOperationError.ValidationFailed,
                "Mã Kanji không hợp lệ.",
                "invalid-kanji-id"));
        }

        var normalizedReason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();
        if (normalizedReason is { Length: > 500 })
        {
            return Task.FromResult(AdminKanjiOperationResult<AdminKanjiDetailWithETagDto>.Fail(
                AdminKanjiOperationError.ValidationFailed,
                "Lý do trả về bản nháp không được vượt quá 500 ký tự.",
                "invalid-return-draft-reason"));
        }

        var url = string.Create(CultureInfo.InvariantCulture, $"/api/v1/admin/kanji/{id}/return-draft");
        return SendDetailMutationAsync(
            HttpMethod.Post,
            url,
            eTag: eTag,
            requireETag: true,
            content: JsonContent.Create(new ApiReturnDraftKanjiRequest(normalizedReason), options: JsonOptions),
            actionDescription: "trả Kanji về bản nháp (InReview → Draft)",
            ct);
    }

    public Task<AdminKanjiOperationResult<AdminKanjiDetailWithETagDto>> PublishKanjiAsync(
        int id,
        string eTag,
        CancellationToken ct = default)
    {
        if (id <= 0)
        {
            return Task.FromResult(AdminKanjiOperationResult<AdminKanjiDetailWithETagDto>.Fail(
                AdminKanjiOperationError.ValidationFailed,
                "Mã Kanji không hợp lệ.",
                "invalid-kanji-id"));
        }

        var url = string.Create(CultureInfo.InvariantCulture, $"/api/v1/admin/kanji/{id}/publish");
        return SendDetailMutationAsync(
            HttpMethod.Post,
            url,
            eTag: eTag,
            requireETag: true,
            content: null,
            actionDescription: "xuất bản Kanji (InReview → Published)",
            ct);
    }

    public Task<AdminKanjiOperationResult<AdminKanjiDetailWithETagDto>> ArchiveKanjiAsync(
        int id,
        string eTag,
        CancellationToken ct = default)
    {
        if (id <= 0)
        {
            return Task.FromResult(AdminKanjiOperationResult<AdminKanjiDetailWithETagDto>.Fail(
                AdminKanjiOperationError.ValidationFailed,
                "Mã Kanji không hợp lệ.",
                "invalid-kanji-id"));
        }

        var url = string.Create(CultureInfo.InvariantCulture, $"/api/v1/admin/kanji/{id}/archive");
        return SendDetailMutationAsync(
            HttpMethod.Post,
            url,
            eTag: eTag,
            requireETag: true,
            content: null,
            actionDescription: "lưu trữ Kanji (Archive)",
            ct);
    }

    public async Task<AdminKanjiOperationResult<IReadOnlyList<AdminKanjiRevisionItemDto>>> ListRevisionsAsync(
        int id,
        CancellationToken ct = default)
    {
        if (id <= 0)
        {
            return AdminKanjiOperationResult<IReadOnlyList<AdminKanjiRevisionItemDto>>.Fail(
                AdminKanjiOperationError.ValidationFailed,
                "Mã Kanji không hợp lệ.",
                "invalid-kanji-id");
        }

        var url = string.Create(CultureInfo.InvariantCulture, $"/api/v1/admin/kanji/{id}/revisions");
        var client = httpClientFactory.CreateClient(AdminBearerTokenHandler.AuthenticatedHttpClientName);

        HttpResponseMessage response;
        try
        {
            response = await client.GetAsync(url, ct);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            logger.LogWarning(ex, "Không thể tải lịch sử phiên bản Kanji từ {Url}.", url);
            return AdminKanjiOperationResult<IReadOnlyList<AdminKanjiRevisionItemDto>>.Fail(
                AdminKanjiOperationError.ApiUnavailable,
                "Không thể kết nối tới máy chủ API để tải lịch sử phiên bản Kanji.",
                "api-unavailable");
        }

        using (response)
        {
            if (!response.IsSuccessStatusCode)
            {
                return await MapFailureResponseAsync<IReadOnlyList<AdminKanjiRevisionItemDto>>(response, ct);
            }

            var revisions = await response.Content.ReadFromJsonAsync<List<AdminKanjiRevisionItemDto>>(JsonOptions, ct);
            if (revisions is null)
            {
                return AdminKanjiOperationResult<IReadOnlyList<AdminKanjiRevisionItemDto>>.Fail(
                    AdminKanjiOperationError.ApiUnavailable,
                    "Dữ liệu lịch sử phiên bản Kanji trả về từ máy chủ không hợp lệ.",
                    "invalid-payload");
            }

            return AdminKanjiOperationResult<IReadOnlyList<AdminKanjiRevisionItemDto>>.Success(revisions);
        }
    }

    public async Task<AdminKanjiOperationResult<AdminKanjiDetailWithETagDto>> RollbackRevisionAsync(
        int id,
        int targetVersion,
        string eTag,
        string? reason = null,
        CancellationToken ct = default)
    {
        if (id <= 0 || targetVersion < 1)
        {
            return AdminKanjiOperationResult<AdminKanjiDetailWithETagDto>.Fail(
                AdminKanjiOperationError.ValidationFailed,
                "Mã Kanji hoặc số phiên bản cần khôi phục không hợp lệ.",
                "invalid-rollback-target");
        }

        if (string.IsNullOrWhiteSpace(eTag))
        {
            return AdminKanjiOperationResult<AdminKanjiDetailWithETagDto>.Fail(
                AdminKanjiOperationError.PreconditionRequired,
                "Thiếu ETag đồng thời (If-Match). Vui lòng tải lại chi tiết Kanji trước khi khôi phục.",
                "precondition-required");
        }

        var normalizedReason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();
        if (normalizedReason is { Length: > 500 })
        {
            return AdminKanjiOperationResult<AdminKanjiDetailWithETagDto>.Fail(
                AdminKanjiOperationError.ValidationFailed,
                "Lý do khôi phục không được vượt quá 500 ký tự.",
                "invalid-rollback-reason");
        }

        var url = string.Create(CultureInfo.InvariantCulture, $"/api/v1/admin/kanji/{id}/revisions/{targetVersion}/rollback");
        return await SendDetailMutationAsync(
            HttpMethod.Post,
            url,
            eTag: eTag,
            requireETag: true,
            content: JsonContent.Create(new ApiRollbackKanjiRevisionRequest(normalizedReason), options: JsonOptions),
            actionDescription: "khôi phục phiên bản Kanji",
            ct);
    }

    private async Task<AdminKanjiOperationResult<AdminKanjiDetailWithETagDto>> SendDetailMutationAsync(
        HttpMethod method,
        string url,
        string? eTag,
        bool requireETag,
        HttpContent? content,
        string actionDescription,
        CancellationToken ct)
    {
        if (requireETag && string.IsNullOrWhiteSpace(eTag))
        {
            return AdminKanjiOperationResult<AdminKanjiDetailWithETagDto>.Fail(
                AdminKanjiOperationError.PreconditionRequired,
                $"Thiếu ETag đồng thời (If-Match). Vui lòng tải lại chi tiết Kanji trước khi {actionDescription}.",
                "precondition-required");
        }

        var client = httpClientFactory.CreateClient(AdminBearerTokenHandler.AuthenticatedHttpClientName);
        using var request = new HttpRequestMessage(method, url)
        {
            Content = content
        };

        if (!string.IsNullOrWhiteSpace(eTag))
        {
            request.Headers.TryAddWithoutValidation("If-Match", eTag.Trim());
        }

        HttpResponseMessage response;
        try
        {
            response = await client.SendAsync(request, ct);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            logger.LogWarning(ex, "Không thể {Action} tới {Url}.", actionDescription, url);
            return AdminKanjiOperationResult<AdminKanjiDetailWithETagDto>.Fail(
                AdminKanjiOperationError.ApiUnavailable,
                $"Không thể kết nối tới máy chủ API để {actionDescription}.",
                "api-unavailable");
        }

        using (response)
        {
            if (!response.IsSuccessStatusCode)
            {
                return await MapFailureResponseAsync<AdminKanjiDetailWithETagDto>(response, ct);
            }

            var detail = await response.Content.ReadFromJsonAsync<AdminKanjiDetailDto>(JsonOptions, ct);
            if (detail is null)
            {
                return AdminKanjiOperationResult<AdminKanjiDetailWithETagDto>.Fail(
                    AdminKanjiOperationError.ApiUnavailable,
                    $"Phản hồi {actionDescription} từ máy chủ không hợp lệ.",
                    "invalid-payload");
            }

            var updatedETag = response.Headers.ETag?.Tag ?? string.Empty;
            return AdminKanjiOperationResult<AdminKanjiDetailWithETagDto>.Success(
                new AdminKanjiDetailWithETagDto(detail, updatedETag));
        }
    }

    private static async Task<AdminKanjiOperationResult<T>> MapFailureResponseAsync<T>(
        HttpResponseMessage response,
        CancellationToken ct)
    {
        ApiProblemDetailsDto? problem = null;
        try
        {
            problem = await response.Content.ReadFromJsonAsync<ApiProblemDetailsDto>(JsonOptions, ct);
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException)
        {
            /* Phản hồi lỗi không ở định dạng JSON ProblemDetails */
        }

        var errorCode = problem?.Type;

        return (response.StatusCode, errorCode) switch
        {
            (HttpStatusCode.Unauthorized, _) => AdminKanjiOperationResult<T>.Fail(
                AdminKanjiOperationError.Unauthorized,
                "Phiên đăng nhập JWT đã hết hạn hoặc không hợp lệ. Vui lòng đăng nhập lại.",
                errorCode ?? "unauthorized"),
            (HttpStatusCode.Forbidden, _) => AdminKanjiOperationResult<T>.Fail(
                AdminKanjiOperationError.Forbidden,
                "Bạn cần quyền Editor hoặc Admin (EditorOrAdmin) để truy cập học liệu Kanji.",
                errorCode ?? "forbidden"),
            (HttpStatusCode.NotFound, "kanji-revision-not-found") => AdminKanjiOperationResult<T>.Fail(
                AdminKanjiOperationError.RevisionNotFound,
                "Không tìm thấy phiên bản KanjiRevision yêu cầu khôi phục.",
                errorCode),
            (HttpStatusCode.NotFound, _) => AdminKanjiOperationResult<T>.Fail(
                AdminKanjiOperationError.NotFound,
                "Không tìm thấy dữ liệu Kanji yêu cầu.",
                errorCode ?? "kanji-not-found"),
            (HttpStatusCode.Conflict, "kanji-duplicate") => AdminKanjiOperationResult<T>.Fail(
                AdminKanjiOperationError.Duplicate,
                !string.IsNullOrWhiteSpace(problem?.Detail)
                    ? problem.Detail!
                    : "Chữ Kanji này đã tồn tại trong hệ thống.",
                errorCode),
            (HttpStatusCode.Conflict, "kanji-not-editable") => AdminKanjiOperationResult<T>.Fail(
                AdminKanjiOperationError.NotEditable,
                "Chữ Kanji đang ở trạng thái Archived nên không thể chỉnh sửa hoặc khôi phục.",
                errorCode),
            (HttpStatusCode.Conflict, "kanji-invalid-status-transition") => AdminKanjiOperationResult<T>.Fail(
                AdminKanjiOperationError.InvalidStatusTransition,
                !string.IsNullOrWhiteSpace(problem?.Detail)
                    ? problem.Detail!
                    : "Chuyển đổi trạng thái Kanji không hợp lệ theo luồng Draft ⇄ InReview → Published.",
                errorCode),
            (HttpStatusCode.PreconditionFailed, _) => AdminKanjiOperationResult<T>.Fail(
                AdminKanjiOperationError.PreconditionFailed,
                "Chữ Kanji vừa được người khác thay đổi (ETag không khớp). Vui lòng tải lại trước khi thao tác.",
                errorCode ?? "precondition-failed"),
            (HttpStatusCode.PreconditionRequired, _) => AdminKanjiOperationResult<T>.Fail(
                AdminKanjiOperationError.PreconditionRequired,
                "Thiếu tiêu đề If-Match (ETag đồng thời) cho thao tác cập nhật Kanji.",
                errorCode ?? "precondition-required"),
            (HttpStatusCode.UnprocessableEntity, _) => AdminKanjiOperationResult<T>.Fail(
                AdminKanjiOperationError.CorruptSnapshot,
                "Bản chụp JSON của phiên bản bị lỗi hoặc không tương thích.",
                errorCode ?? "kanji-revision-corrupt"),
            (HttpStatusCode.BadRequest, "kanji-incomplete-content") => AdminKanjiOperationResult<T>.Fail(
                AdminKanjiOperationError.IncompleteContent,
                !string.IsNullOrWhiteSpace(problem?.Detail)
                    ? problem.Detail!
                    : "Chữ Kanji thiếu học liệu media hoặc phiên âm bắt buộc theo FR-005 AC-01 nên phải giữ ở Draft/InReview.",
                errorCode),
            (HttpStatusCode.BadRequest, _) => AdminKanjiOperationResult<T>.Fail(
                AdminKanjiOperationError.ValidationFailed,
                !string.IsNullOrWhiteSpace(problem?.Detail)
                    ? problem.Detail!
                    : "Tham số hoặc dữ liệu biểu mẫu Kanji không hợp lệ.",
                errorCode ?? "validation-error"),
            _ => AdminKanjiOperationResult<T>.Fail(
                AdminKanjiOperationError.ApiUnavailable,
                !string.IsNullOrWhiteSpace(problem?.Detail)
                    ? problem.Detail!
                    : $"Máy chủ trả về mã lỗi {(int)response.StatusCode}.",
                errorCode ?? "api-error")
        };
    }

    private static string BuildListKanjiUrl(
        int page,
        int pageSize,
        int? level,
        string? canonicalStatus,
        string? normalizedSearch)
    {
        var parts = new List<string>(5)
        {
            $"page={page.ToString(CultureInfo.InvariantCulture)}",
            $"pageSize={pageSize.ToString(CultureInfo.InvariantCulture)}"
        };

        if (level.HasValue)
        {
            parts.Add($"level={level.Value.ToString(CultureInfo.InvariantCulture)}");
        }

        if (!string.IsNullOrWhiteSpace(canonicalStatus))
        {
            parts.Add($"status={Uri.EscapeDataString(canonicalStatus)}");
        }

        if (!string.IsNullOrWhiteSpace(normalizedSearch))
        {
            parts.Add($"q={Uri.EscapeDataString(normalizedSearch)}");
        }

        return $"/api/v1/admin/kanji?{string.Join('&', parts)}";
    }
}
