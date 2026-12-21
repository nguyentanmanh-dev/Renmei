using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Options;
using Renmei.AdminWeb.Configuration;

namespace Renmei.AdminWeb.Auth;

public sealed class AdminAuthService(
    IHttpClientFactory httpClientFactory,
    IAdminSessionStorage sessionStorage,
    IOptions<AdminApiOptions> apiOptions,
    TimeProvider clock,
    ILogger<AdminAuthService> logger) : IAdminAuthService, IDisposable
{
    public const string AuthHttpClientName = "RenmeiAuthApi";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly SemaphoreSlim _refreshGate = new(1, 1);

    public event Action<AdminAuthSession?>? SessionChanged;

    public async Task<AdminLoginResult> LoginAsync(
        string email,
        string password,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(password))
        {
            return AdminLoginResult.Fail(
                AdminLoginError.InvalidInput,
                "Vui lòng nhập đầy đủ Email và mật khẩu.");
        }

        var trimmedEmail = email.Trim();
        var client = httpClientFactory.CreateClient(AuthHttpClientName);

        HttpResponseMessage response;
        try
        {
            response = await client.PostAsJsonAsync(
                "/api/v1/auth/login",
                new ApiLoginRequest(trimmedEmail, password),
                JsonOptions,
                ct);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            logger.LogWarning(ex, "Không thể kết nối tới Renmei.WebApi khi đăng nhập Admin Portal.");
            return AdminLoginResult.Fail(
                AdminLoginError.ApiUnavailable,
                "Không thể kết nối tới máy chủ API. Vui lòng kiểm tra dịch vụ Backend.");
        }

        using (response)
        {
            if (response.StatusCode == HttpStatusCode.Unauthorized)
            {
                return AdminLoginResult.Fail(
                    AdminLoginError.InvalidCredentials,
                    "Email hoặc mật khẩu không chính xác.");
            }

            if (response.StatusCode == HttpStatusCode.Forbidden)
            {
                return AdminLoginResult.Fail(
                    AdminLoginError.AccountLocked,
                    "Tài khoản đã bị khóa hoặc tạm ngưng hoạt động.");
            }

            if (response.StatusCode == HttpStatusCode.BadRequest)
            {
                return AdminLoginResult.Fail(
                    AdminLoginError.InvalidInput,
                    "Thông tin đăng nhập không hợp lệ.");
            }

            if (!response.IsSuccessStatusCode)
            {
                return AdminLoginResult.Fail(
                    AdminLoginError.ApiUnavailable,
                    $"Máy chủ trả về mã lỗi {(int)response.StatusCode}. Vui lòng thử lại sau.");
            }

            var tokenDto = await response.Content.ReadFromJsonAsync<ApiTokenResponseDto>(JsonOptions, ct);
            if (tokenDto is null
                || string.IsNullOrWhiteSpace(tokenDto.AccessToken)
                || string.IsNullOrWhiteSpace(tokenDto.RefreshToken))
            {
                return AdminLoginResult.Fail(
                    AdminLoginError.ApiUnavailable,
                    "Phản hồi xác thực từ máy chủ không hợp lệ.");
            }

            if (!TryBuildSessionFromTokenResponse(tokenDto, trimmedEmail, out var session, out var hasPortalAccess))
            {
                if (!hasPortalAccess)
                {
                    await BestEffortRevokeOnServerAsync(client, tokenDto.AccessToken, tokenDto.RefreshToken, ct);
                    return AdminLoginResult.Fail(
                        AdminLoginError.ForbiddenRole,
                        "Tài khoản học viên không có quyền truy cập cổng Quản trị (yêu cầu vai trò Editor hoặc Admin).");
                }

                return AdminLoginResult.Fail(
                    AdminLoginError.ApiUnavailable,
                    "Không thể giải mã thông tin định danh từ JWT Access Token.");
            }

            await sessionStorage.SaveAsync(session!, ct);
            SessionChanged?.Invoke(session);

            logger.LogInformation(
                "Admin portal sign-in succeeded for user {UserId} with roles [{Roles}].",
                session!.UserId,
                string.Join(",", session.Roles));

            return AdminLoginResult.Success(session);
        }
    }

    public async Task<AdminAuthSession?> GetValidSessionAsync(CancellationToken ct = default)
    {
        var session = await sessionStorage.LoadAsync(ct);
        if (session is null)
        {
            return null;
        }

        if (!AdminAuthorizationPolicies.HasPortalAccess(session.Roles))
        {
            await ClearAndNotifyAsync(ct);
            return null;
        }

        var skew = TimeSpan.FromSeconds(Math.Max(0, apiOptions.Value.RefreshSkewSeconds));
        if (!JwtTokenParser.IsTokenExpiredOrNearExpiry(session.ExpiresAtUtc, clock.GetUtcNow(), skew))
        {
            return session;
        }

        return await TryRefreshSessionAsync(ct);
    }

    public async Task<AdminAuthSession?> TryRefreshSessionAsync(CancellationToken ct = default)
    {
        var tokenBeforeWait = sessionStorage.CurrentSession?.AccessToken;

        await _refreshGate.WaitAsync(ct);
        try
        {
            var current = await sessionStorage.LoadAsync(ct);
            if (current is null || string.IsNullOrWhiteSpace(current.RefreshToken))
            {
                return null;
            }

            var skew = TimeSpan.FromSeconds(Math.Max(0, apiOptions.Value.RefreshSkewSeconds));
            if (!string.IsNullOrWhiteSpace(tokenBeforeWait)
                && !string.Equals(current.AccessToken, tokenBeforeWait, StringComparison.Ordinal)
                && AdminAuthorizationPolicies.HasPortalAccess(current.Roles)
                && !JwtTokenParser.IsTokenExpiredOrNearExpiry(current.ExpiresAtUtc, clock.GetUtcNow(), skew))
            {
                return current;
            }

            var client = httpClientFactory.CreateClient(AuthHttpClientName);
            HttpResponseMessage response;
            try
            {
                response = await client.PostAsJsonAsync(
                    "/api/v1/auth/refresh",
                    new ApiRefreshRequest(current.RefreshToken),
                    JsonOptions,
                    ct);
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
            {
                logger.LogWarning(ex, "Không thể làm mới JWT cho người dùng {UserId} do lỗi kết nối API.", current.UserId);
                if (JwtTokenParser.IsTokenExpiredOrNearExpiry(current.ExpiresAtUtc, clock.GetUtcNow(), TimeSpan.Zero))
                {
                    await ClearAndNotifyAsync(ct);
                    return null;
                }

                return current;
            }

            using (response)
            {
                if (!response.IsSuccessStatusCode)
                {
                    await ClearAndNotifyAsync(ct);
                    return null;
                }

                var refreshedDto = await response.Content.ReadFromJsonAsync<ApiTokenResponseDto>(JsonOptions, ct);
                var hasPortalAccess = true;
                AdminAuthSession? refreshedSession = null;

                if (refreshedDto is null
                    || !TryBuildSessionFromTokenResponse(refreshedDto, current.Email, out refreshedSession, out hasPortalAccess)
                    || !hasPortalAccess)
                {
                    if (refreshedDto is not null && !hasPortalAccess)
                    {
                        await BestEffortRevokeOnServerAsync(client, refreshedDto.AccessToken, refreshedDto.RefreshToken, ct);
                    }

                    await ClearAndNotifyAsync(ct);
                    return null;
                }

                var mergedSession = string.IsNullOrWhiteSpace(refreshedSession!.DisplayName) && !string.IsNullOrWhiteSpace(current.DisplayName)
                    ? refreshedSession with { DisplayName = current.DisplayName }
                    : refreshedSession;

                await sessionStorage.SaveAsync(mergedSession, ct);
                SessionChanged?.Invoke(mergedSession);
                return mergedSession;
            }
        }
        finally
        {
            _refreshGate.Release();
        }
    }

    public async Task LogoutAsync(CancellationToken ct = default)
    {
        var existing = await sessionStorage.LoadAsync(ct);
        await ClearAndNotifyAsync(ct);

        if (existing is null || string.IsNullOrWhiteSpace(existing.RefreshToken))
        {
            return;
        }

        var client = httpClientFactory.CreateClient(AuthHttpClientName);
        await BestEffortRevokeOnServerAsync(client, existing.AccessToken, existing.RefreshToken, ct);
        logger.LogInformation("Admin portal sign-out completed for user {UserId}.", existing.UserId);
    }

    public void Dispose() => _refreshGate.Dispose();

    private bool TryBuildSessionFromTokenResponse(
        ApiTokenResponseDto dto,
        string fallbackEmail,
        out AdminAuthSession? session,
        out bool hasPortalAccess)
    {
        session = null;
        hasPortalAccess = true;

        if (!JwtTokenParser.TryParseJwtClaims(dto.AccessToken, out var parsedJwt))
        {
            return false;
        }

        var roles = parsedJwt.Roles.Count > 0
            ? parsedJwt.Roles
            : (dto.User?.Roles ?? [])
                .Where(r => !string.IsNullOrWhiteSpace(r))
                .Select(r => r.Trim())
                .Distinct(StringComparer.Ordinal)
                .ToList();

        if (!AdminAuthorizationPolicies.HasPortalAccess(roles))
        {
            hasPortalAccess = false;
            return false;
        }

        var userId = parsedJwt.UserId ?? dto.User?.Id ?? Guid.Empty;
        if (userId == Guid.Empty)
        {
            return false;
        }

        var nowUtc = clock.GetUtcNow();
        var expiresAtUtc = parsedJwt.ExpiresAtUtc
                           ?? nowUtc.AddSeconds(dto.ExpiresInSeconds > 0 ? dto.ExpiresInSeconds : 900);

        if (expiresAtUtc <= nowUtc)
        {
            return false;
        }

        var resolvedEmail = !string.IsNullOrWhiteSpace(dto.User?.Email)
            ? dto.User.Email.Trim()
            : fallbackEmail;

        session = new AdminAuthSession(
            UserId: userId,
            Email: resolvedEmail,
            DisplayName: dto.User?.DisplayName,
            Roles: roles,
            AccessToken: dto.AccessToken,
            RefreshToken: dto.RefreshToken,
            ExpiresAtUtc: expiresAtUtc);

        return true;
    }

    private async Task ClearAndNotifyAsync(CancellationToken ct)
    {
        await sessionStorage.ClearAsync(ct);
        SessionChanged?.Invoke(null);
    }

    private static async Task BestEffortRevokeOnServerAsync(
        HttpClient client,
        string accessToken,
        string refreshToken,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(refreshToken))
        {
            return;
        }

        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/logout")
            {
                Content = JsonContent.Create(new ApiRefreshRequest(refreshToken), options: JsonOptions)
            };

            if (!string.IsNullOrWhiteSpace(accessToken))
            {
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
            }

            using var _ = await client.SendAsync(req, ct);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            // Bỏ qua lỗi mạng khi thu hồi best-effort; phiên cục bộ đã được xóa sạch.
        }
    }
}
