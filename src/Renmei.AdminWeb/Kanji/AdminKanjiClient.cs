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

        return response.StatusCode switch
        {
            HttpStatusCode.Unauthorized => AdminKanjiOperationResult<T>.Fail(
                AdminKanjiOperationError.Unauthorized,
                "Phiên đăng nhập JWT đã hết hạn hoặc không hợp lệ. Vui lòng đăng nhập lại.",
                errorCode ?? "unauthorized"),
            HttpStatusCode.Forbidden => AdminKanjiOperationResult<T>.Fail(
                AdminKanjiOperationError.Forbidden,
                "Bạn cần quyền Editor hoặc Admin (EditorOrAdmin) để truy cập danh sách học liệu Kanji.",
                errorCode ?? "forbidden"),
            HttpStatusCode.NotFound => AdminKanjiOperationResult<T>.Fail(
                AdminKanjiOperationError.NotFound,
                "Không tìm thấy dữ liệu Kanji yêu cầu.",
                errorCode ?? "kanji-not-found"),
            HttpStatusCode.BadRequest => AdminKanjiOperationResult<T>.Fail(
                AdminKanjiOperationError.ValidationFailed,
                !string.IsNullOrWhiteSpace(problem?.Detail)
                    ? problem.Detail!
                    : "Tham số lọc hoặc tìm kiếm Kanji không hợp lệ.",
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
