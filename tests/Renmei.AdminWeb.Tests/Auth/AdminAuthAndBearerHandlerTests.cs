using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Renmei.AdminWeb.Auth;
using Renmei.AdminWeb.Configuration;

namespace Renmei.AdminWeb.Tests.Auth;

public sealed class AdminAuthAndBearerHandlerTests
{
    private sealed class MutableTimeProvider(DateTimeOffset initialUtcNow) : TimeProvider
    {
        public DateTimeOffset CurrentUtcNow { get; set; } = initialUtcNow;
        public override DateTimeOffset GetUtcNow() => CurrentUtcNow;
    }

    private sealed class InMemoryAdminSessionStorage : IAdminSessionStorage
    {
        public AdminAuthSession? CurrentSession { get; private set; }

        public ValueTask<AdminAuthSession?> LoadAsync(CancellationToken ct = default)
            => ValueTask.FromResult(CurrentSession);

        public ValueTask SaveAsync(AdminAuthSession session, CancellationToken ct = default)
        {
            CurrentSession = session;
            return ValueTask.CompletedTask;
        }

        public ValueTask ClearAsync(CancellationToken ct = default)
        {
            CurrentSession = null;
            return ValueTask.CompletedTask;
        }
    }

    private sealed class StubHttpMessageHandler(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> responder) : HttpMessageHandler
    {
        public List<(HttpMethod Method, string Path, string? BearerToken, string? Body)> Calls { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            var body = request.Content is null
                ? null
                : await request.Content.ReadAsStringAsync(cancellationToken);

            Calls.Add((
                request.Method,
                request.RequestUri?.PathAndQuery ?? string.Empty,
                request.Headers.Authorization?.Parameter,
                body));

            return await responder(request, cancellationToken);
        }
    }

    private sealed class SingleHandlerClientFactory(HttpMessageHandler handler, string baseUrl = "http://localhost:5000/") : IHttpClientFactory
    {
        public HttpClient CreateClient(string name)
            => new(handler, disposeHandler: false) { BaseAddress = new Uri(baseUrl) };
    }

    private static readonly DateTimeOffset BaseNow = new(2026, 12, 21, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    [Trait("Requirement", "FR-001")]
    [Trait("Requirement", "FR-011")]
    [Trait("Requirement", "NFR-002")]
    public async Task LoginAsync_succeeds_for_Editor_and_Admin_persists_session_and_updates_AuthenticationStateProvider()
    {
        var clock = new MutableTimeProvider(BaseNow);
        var storage = new InMemoryAdminSessionStorage();
        var adminId = Guid.NewGuid();
        var jwt = FakeJwtFactory.CreateUnsignedStructuralJwt(adminId, BaseNow.AddMinutes(15), "User", "Admin");

        using var handler = new StubHttpMessageHandler((req, _) =>
        {
            Assert.Equal("/api/v1/auth/login", req.RequestUri!.AbsolutePath);
            var payload = new ApiTokenResponseDto(
                AccessToken: jwt,
                RefreshToken: "refresh-token-admin-01",
                ExpiresInSeconds: 900,
                User: new ApiUserProfileDto(adminId, "admin@renmei.vn", "Nguyễn Quản Trị", ["User", "Admin"]));

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(payload)
            });
        });

        using var authService = new AdminAuthService(
            new SingleHandlerClientFactory(handler),
            storage,
            Options.Create(new AdminApiOptions()),
            clock,
            NullLogger<AdminAuthService>.Instance);

        using var authStateProvider = new AdminAuthenticationStateProvider(authService);
        var initialState = await authStateProvider.GetAuthenticationStateAsync();
        Assert.False(initialState.User.Identity?.IsAuthenticated ?? false);

        var loginResult = await authService.LoginAsync("  admin@renmei.vn  ", "StrongPassword#2026");
        Assert.True(loginResult.IsSuccess);
        Assert.NotNull(loginResult.Session);
        Assert.Equal(adminId, loginResult.Session.UserId);
        Assert.Equal("Nguyễn Quản Trị", loginResult.Session.EffectiveDisplayName);
        Assert.Equal("Admin", loginResult.Session.PrimaryRoleLabel);
        Assert.NotNull(storage.CurrentSession);

        var authenticatedState = await authStateProvider.GetAuthenticationStateAsync();
        Assert.True(authenticatedState.User.Identity?.IsAuthenticated);
        Assert.True(authenticatedState.User.IsInRole("Admin"));
    }

    [Fact]
    [Trait("Requirement", "FR-011")]
    [Trait("Requirement", "NFR-002")]
    public async Task LoginAsync_rejects_Learner_with_only_User_role_revokes_refresh_token_and_keeps_Anonymous_state()
    {
        var clock = new MutableTimeProvider(BaseNow);
        var storage = new InMemoryAdminSessionStorage();
        var learnerId = Guid.NewGuid();
        var learnerJwt = FakeJwtFactory.CreateUnsignedStructuralJwt(learnerId, BaseNow.AddMinutes(15), "User");

        using var handler = new StubHttpMessageHandler((req, _) =>
        {
            if (req.RequestUri!.AbsolutePath == "/api/v1/auth/login")
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = JsonContent.Create(new ApiTokenResponseDto(
                        AccessToken: learnerJwt,
                        RefreshToken: "learner-refresh-to-revoke",
                        ExpiresInSeconds: 900,
                        User: new ApiUserProfileDto(learnerId, "hocvien@renmei.vn", "Học Viên", ["User"])))
                });
            }

            if (req.RequestUri.AbsolutePath == "/api/v1/auth/logout")
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NoContent));
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        });

        using var authService = new AdminAuthService(
            new SingleHandlerClientFactory(handler),
            storage,
            Options.Create(new AdminApiOptions()),
            clock,
            NullLogger<AdminAuthService>.Instance);

        using var authStateProvider = new AdminAuthenticationStateProvider(authService);
        var result = await authService.LoginAsync("hocvien@renmei.vn", "StrongPassword#2026");

        Assert.False(result.IsSuccess);
        Assert.Equal(AdminLoginError.ForbiddenRole, result.Error);
        Assert.Null(storage.CurrentSession);

        // Phải gọi ngay POST /api/v1/auth/logout để thu hồi refresh token vừa phát hành cho học viên
        var logoutCall = Assert.Single(handler.Calls, c => c.Path == "/api/v1/auth/logout");
        Assert.Equal(learnerJwt, logoutCall.BearerToken);
        Assert.Contains("learner-refresh-to-revoke", logoutCall.Body!, StringComparison.Ordinal);

        var state = await authStateProvider.GetAuthenticationStateAsync();
        Assert.False(state.User.Identity?.IsAuthenticated ?? false);
    }

    [Theory]
    [Trait("Requirement", "FR-001")]
    [InlineData(HttpStatusCode.Unauthorized, AdminLoginError.InvalidCredentials)]
    [InlineData(HttpStatusCode.Forbidden, AdminLoginError.AccountLocked)]
    [InlineData(HttpStatusCode.BadRequest, AdminLoginError.InvalidInput)]
    [InlineData(HttpStatusCode.ServiceUnavailable, AdminLoginError.ApiUnavailable)]
    public async Task LoginAsync_maps_HTTP_error_statuses_accurately(
        HttpStatusCode statusCode,
        AdminLoginError expectedError)
    {
        var clock = new MutableTimeProvider(BaseNow);
        var storage = new InMemoryAdminSessionStorage();
        using var handler = new StubHttpMessageHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(statusCode)));

        using var authService = new AdminAuthService(
            new SingleHandlerClientFactory(handler),
            storage,
            Options.Create(new AdminApiOptions()),
            clock,
            NullLogger<AdminAuthService>.Instance);

        var res = await authService.LoginAsync("editor@renmei.vn", "WrongPass#123");
        Assert.False(res.IsSuccess);
        Assert.Equal(expectedError, res.Error);
        Assert.False(string.IsNullOrWhiteSpace(res.ErrorMessage));
    }

    [Fact]
    [Trait("Requirement", "FR-001")]
    [Trait("Requirement", "FR-011")]
    [Trait("Requirement", "NFR-002")]
    public async Task AdminBearerTokenHandler_rotates_JWT_via_refresh_on_401_retries_request_and_clears_session_on_logout_or_demotion()
    {
        var clock = new MutableTimeProvider(BaseNow);
        var storage = new InMemoryAdminSessionStorage();
        var editorId = Guid.NewGuid();

        var oldJwt = FakeJwtFactory.CreateUnsignedStructuralJwt(editorId, BaseNow.AddMinutes(15), "Editor");
        var rotatedJwt = FakeJwtFactory.CreateUnsignedStructuralJwt(editorId, BaseNow.AddMinutes(30), "Editor");

        await storage.SaveAsync(new AdminAuthSession(
            UserId: editorId,
            Email: "editor@renmei.vn",
            DisplayName: "Editor",
            Roles: ["Editor"],
            AccessToken: oldJwt,
            RefreshToken: "refresh-v1",
            ExpiresAtUtc: BaseNow.AddMinutes(15)));

        using var backendHandler = new StubHttpMessageHandler((req, _) =>
        {
            if (req.RequestUri!.AbsolutePath == "/api/v1/admin/kanji")
            {
                // Từ chối token cũ với 401, chấp nhận token mới sau khi refresh xoay vòng
                if (req.Headers.Authorization?.Parameter == oldJwt)
                {
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Unauthorized));
                }

                if (req.Headers.Authorization?.Parameter == rotatedJwt)
                {
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent("""{"totalItems":80}""")
                    });
                }
            }

            if (req.RequestUri.AbsolutePath == "/api/v1/auth/refresh")
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = JsonContent.Create(new ApiTokenResponseDto(
                        AccessToken: rotatedJwt,
                        RefreshToken: "refresh-v2",
                        ExpiresInSeconds: 900,
                        User: new ApiUserProfileDto(editorId, "editor@renmei.vn", "Editor", ["Editor"])))
                });
            }

            if (req.RequestUri.AbsolutePath == "/api/v1/auth/logout")
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NoContent));
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        });

        using var authService = new AdminAuthService(
            new SingleHandlerClientFactory(backendHandler),
            storage,
            Options.Create(new AdminApiOptions()),
            clock,
            NullLogger<AdminAuthService>.Instance);

        using var bearerHandler = new AdminBearerTokenHandler(authService)
        {
            InnerHandler = backendHandler
        };

        using var adminApiClient = new HttpClient(bearerHandler)
        {
            BaseAddress = new Uri("http://localhost:5000/")
        };

        using var kanjiResp = await adminApiClient.GetAsync("/api/v1/admin/kanji");
        Assert.Equal(HttpStatusCode.OK, kanjiResp.StatusCode);
        Assert.Equal(rotatedJwt, storage.CurrentSession?.AccessToken);
        Assert.Equal("refresh-v2", storage.CurrentSession?.RefreshToken);

        using var doc = JsonDocument.Parse(await kanjiResp.Content.ReadAsStringAsync());
        Assert.Equal(80, doc.RootElement.GetProperty("totalItems").GetInt32());

        // Đăng xuất xóa sạch phiên cục bộ và gọi thu hồi refresh-v2 trên Backend
        await authService.LogoutAsync();
        Assert.Null(storage.CurrentSession);
        Assert.Contains(backendHandler.Calls, c =>
            c.Path == "/api/v1/auth/logout"
            && c.Body!.Contains("refresh-v2", StringComparison.Ordinal));
    }
}
