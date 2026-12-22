using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Renmei.AdminWeb.Auth;

namespace Renmei.AdminWeb.Users;

public sealed class AdminUsersClient(
    IHttpClientFactory httpClientFactory,
    IAdminAuthService authService,
    ILogger<AdminUsersClient> logger) : IAdminUsersClient
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<AdminUserOperationResult<AdminPagedUsersDto>> ListUsersAsync(
        AdminUsersQuery query,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(query);

        if (query.Page < 1 || query.PageSize is < 1 or > 100)
        {
            return AdminUserOperationResult<AdminPagedUsersDto>.Fail(
                AdminUserOperationError.ValidationFailed,
                "Tham số phân trang không hợp lệ (Page >= 1, PageSize từ 1 đến 100).",
                "invalid-pagination");
        }

        var url = BuildListUsersUrl(query);
        var client = httpClientFactory.CreateClient(AdminBearerTokenHandler.AuthenticatedHttpClientName);

        HttpResponseMessage response;
        try
        {
            response = await client.GetAsync(url, ct);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            logger.LogWarning(ex, "Không thể tải danh sách người dùng từ {Url}.", url);
            return AdminUserOperationResult<AdminPagedUsersDto>.Fail(
                AdminUserOperationError.ApiUnavailable,
                "Không thể kết nối tới máy chủ API để tải danh sách người dùng.",
                "api-unavailable");
        }

        using (response)
        {
            if (!response.IsSuccessStatusCode)
            {
                return await MapFailureResponseAsync<AdminPagedUsersDto>(response, ct);
            }

            var page = await response.Content.ReadFromJsonAsync<AdminPagedUsersDto>(JsonOptions, ct);
            if (page is null)
            {
                return AdminUserOperationResult<AdminPagedUsersDto>.Fail(
                    AdminUserOperationError.ApiUnavailable,
                    "Dữ liệu danh sách người dùng trả về từ máy chủ không hợp lệ.",
                    "invalid-payload");
            }

            return AdminUserOperationResult<AdminPagedUsersDto>.Success(page);
        }
    }

    public async Task<AdminUserOperationResult<AdminUserItemDto>> UpdateUserStatusAsync(
        Guid userId,
        string targetStatus,
        CancellationToken ct = default)
    {
        if (userId == Guid.Empty)
        {
            return AdminUserOperationResult<AdminUserItemDto>.Fail(
                AdminUserOperationError.ValidationFailed,
                "Định danh người dùng không hợp lệ.",
                "invalid-user-id");
        }

        var session = await authService.GetValidSessionAsync(ct);
        if (session is not null && session.UserId == userId)
        {
            return AdminUserOperationResult<AdminUserItemDto>.Fail(
                AdminUserOperationError.SelfLockForbidden,
                "Không thể tự khóa hoặc tự thay đổi trạng thái tài khoản Admin đang đăng nhập (AC-03).",
                "admin-self-lock-forbidden");
        }

        if (!string.Equals(targetStatus, AdminUserStatuses.Active, StringComparison.OrdinalIgnoreCase)
            && !string.Equals(targetStatus, AdminUserStatuses.Locked, StringComparison.OrdinalIgnoreCase))
        {
            return AdminUserOperationResult<AdminUserItemDto>.Fail(
                AdminUserOperationError.ValidationFailed,
                "Trạng thái cập nhật chỉ hỗ trợ Active hoặc Locked.",
                "invalid-user-status");
        }

        var canonicalStatus = string.Equals(targetStatus, AdminUserStatuses.Locked, StringComparison.OrdinalIgnoreCase)
            ? AdminUserStatuses.Locked
            : AdminUserStatuses.Active;

        var client = httpClientFactory.CreateClient(AdminBearerTokenHandler.AuthenticatedHttpClientName);
        using var request = new HttpRequestMessage(HttpMethod.Patch, $"/api/v1/admin/users/{userId:D}/status")
        {
            Content = JsonContent.Create(new ApiUpdateUserStatusRequest(canonicalStatus), options: JsonOptions)
        };

        return await SendMutationAsync(client, request, ct);
    }

    public async Task<AdminUserOperationResult<AdminUserItemDto>> UpdateUserRolesAsync(
        Guid userId,
        IReadOnlyList<int> roleIds,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(roleIds);

        if (userId == Guid.Empty)
        {
            return AdminUserOperationResult<AdminUserItemDto>.Fail(
                AdminUserOperationError.ValidationFailed,
                "Định danh người dùng không hợp lệ.",
                "invalid-user-id");
        }

        var session = await authService.GetValidSessionAsync(ct);
        if (session is not null && session.UserId == userId)
        {
            return AdminUserOperationResult<AdminUserItemDto>.Fail(
                AdminUserOperationError.SelfRoleChangeForbidden,
                "Không thể tự hạ quyền hoặc tự thay đổi vai trò tài khoản Admin đang đăng nhập (AC-03).",
                "admin-self-role-change-forbidden");
        }

        var distinctRoleIds = roleIds.Where(id => id > 0).Distinct().OrderBy(id => id).ToList();
        if (distinctRoleIds.Count == 0)
        {
            return AdminUserOperationResult<AdminUserItemDto>.Fail(
                AdminUserOperationError.ValidationFailed,
                "Tài khoản bắt buộc phải có ít nhất một vai trò hợp lệ.",
                "invalid-roles");
        }

        var client = httpClientFactory.CreateClient(AdminBearerTokenHandler.AuthenticatedHttpClientName);
        using var request = new HttpRequestMessage(HttpMethod.Put, $"/api/v1/admin/users/{userId:D}/roles")
        {
            Content = JsonContent.Create(new ApiUpdateUserRolesRequest(distinctRoleIds), options: JsonOptions)
        };

        return await SendMutationAsync(client, request, ct);
    }

    public async Task<AdminUserOperationResult<AdminUserItemDto>> DeleteUserAsync(
        Guid userId,
        CancellationToken ct = default)
    {
        if (userId == Guid.Empty)
        {
            return AdminUserOperationResult<AdminUserItemDto>.Fail(
                AdminUserOperationError.ValidationFailed,
                "Định danh người dùng không hợp lệ.",
                "invalid-user-id");
        }

        var session = await authService.GetValidSessionAsync(ct);
        if (session is not null && session.UserId == userId)
        {
            return AdminUserOperationResult<AdminUserItemDto>.Fail(
                AdminUserOperationError.SelfDeleteForbidden,
                "Không thể tự xóa tài khoản Admin đang đăng nhập (AC-03).",
                "admin-self-delete-forbidden");
        }

        var client = httpClientFactory.CreateClient(AdminBearerTokenHandler.AuthenticatedHttpClientName);
        using var request = new HttpRequestMessage(HttpMethod.Delete, $"/api/v1/admin/users/{userId:D}");

        return await SendMutationAsync(client, request, ct);
    }

    private async Task<AdminUserOperationResult<AdminUserItemDto>> SendMutationAsync(
        HttpClient client,
        HttpRequestMessage request,
        CancellationToken ct)
    {
        HttpResponseMessage response;
        try
        {
            response = await client.SendAsync(request, ct);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            logger.LogWarning(ex, "Không thể thực thi thao tác quản trị người dùng tới {Method} {Uri}.", request.Method, request.RequestUri);
            return AdminUserOperationResult<AdminUserItemDto>.Fail(
                AdminUserOperationError.ApiUnavailable,
                "Không thể kết nối tới máy chủ API. Vui lòng thử lại sau.",
                "api-unavailable");
        }

        using (response)
        {
            if (!response.IsSuccessStatusCode)
            {
                return await MapFailureResponseAsync<AdminUserItemDto>(response, ct);
            }

            var updated = await response.Content.ReadFromJsonAsync<AdminUserItemDto>(JsonOptions, ct);
            if (updated is null)
            {
                return AdminUserOperationResult<AdminUserItemDto>.Fail(
                    AdminUserOperationError.ApiUnavailable,
                    "Phản hồi cập nhật người dùng từ máy chủ không hợp lệ.",
                    "invalid-payload");
            }

            return AdminUserOperationResult<AdminUserItemDto>.Success(updated);
        }
    }

    private static async Task<AdminUserOperationResult<T>> MapFailureResponseAsync<T>(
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
            /* Phản hồi không phải JSON ProblemDetails */
        }

        var errorCode = problem?.Type;

        return (response.StatusCode, errorCode) switch
        {
            (HttpStatusCode.Conflict, "admin-self-lock-forbidden") => AdminUserOperationResult<T>.Fail(
                AdminUserOperationError.SelfLockForbidden,
                "Không thể tự khóa hoặc tự thay đổi trạng thái tài khoản Admin đang đăng nhập (AC-03).",
                errorCode),
            (HttpStatusCode.Conflict, "admin-self-delete-forbidden") => AdminUserOperationResult<T>.Fail(
                AdminUserOperationError.SelfDeleteForbidden,
                "Không thể tự xóa tài khoản Admin đang đăng nhập (AC-03).",
                errorCode),
            (HttpStatusCode.Conflict, "admin-self-role-change-forbidden") => AdminUserOperationResult<T>.Fail(
                AdminUserOperationError.SelfRoleChangeForbidden,
                "Không thể tự hạ quyền hoặc tự thay đổi vai trò tài khoản Admin đang đăng nhập (AC-03).",
                errorCode),
            (HttpStatusCode.Conflict, "admin-last-active-protected") => AdminUserOperationResult<T>.Fail(
                AdminUserOperationError.LastAdminProtected,
                "Không thể khóa, xóa hoặc hạ quyền tài khoản Quản trị viên hoạt động cuối cùng của hệ thống.",
                errorCode),
            (HttpStatusCode.Conflict, "user-deleted") => AdminUserOperationResult<T>.Fail(
                AdminUserOperationError.UserDeleted,
                "Tài khoản đã bị xóa mềm trước đó nên không thể chỉnh sửa thêm.",
                errorCode),
            (HttpStatusCode.NotFound, _) => AdminUserOperationResult<T>.Fail(
                AdminUserOperationError.NotFound,
                "Không tìm thấy tài khoản người dùng yêu cầu.",
                errorCode ?? "user-not-found"),
            (HttpStatusCode.Unauthorized, _) => AdminUserOperationResult<T>.Fail(
                AdminUserOperationError.Unauthorized,
                "Phiên đăng nhập JWT đã hết hạn hoặc không hợp lệ. Vui lòng đăng nhập lại.",
                errorCode ?? "unauthorized"),
            (HttpStatusCode.Forbidden, _) => AdminUserOperationResult<T>.Fail(
                AdminUserOperationError.Forbidden,
                "Bạn không đủ quyền AdminOnly để thực hiện thao tác quản trị người dùng.",
                errorCode ?? "forbidden"),
            (HttpStatusCode.BadRequest, _) => AdminUserOperationResult<T>.Fail(
                AdminUserOperationError.ValidationFailed,
                !string.IsNullOrWhiteSpace(problem?.Detail)
                    ? problem.Detail!
                    : "Dữ liệu yêu cầu không hợp lệ.",
                errorCode ?? "validation-error"),
            _ => AdminUserOperationResult<T>.Fail(
                AdminUserOperationError.ApiUnavailable,
                !string.IsNullOrWhiteSpace(problem?.Detail)
                    ? problem.Detail!
                    : $"Máy chủ trả về mã lỗi {(int)response.StatusCode}.",
                errorCode ?? "api-error")
        };
    }

    private static string BuildListUsersUrl(AdminUsersQuery query)
    {
        var parts = new List<string>(5)
        {
            $"page={query.Page.ToString(CultureInfo.InvariantCulture)}",
            $"pageSize={query.PageSize.ToString(CultureInfo.InvariantCulture)}"
        };

        if (!string.IsNullOrWhiteSpace(query.Status))
        {
            parts.Add($"status={Uri.EscapeDataString(query.Status.Trim())}");
        }

        if (!string.IsNullOrWhiteSpace(query.Role))
        {
            parts.Add($"role={Uri.EscapeDataString(query.Role.Trim())}");
        }

        if (!string.IsNullOrWhiteSpace(query.Q))
        {
            parts.Add($"q={Uri.EscapeDataString(query.Q.Trim())}");
        }

        return $"/api/v1/admin/users?{string.Join('&', parts)}";
    }
}
