using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Renmei.Application;
using Renmei.Application.Abstractions;
using Renmei.Application.Features.Auth;
using Renmei.Application.Features.UserAdmin;
using Renmei.Domain.Enums;
using Renmei.Domain.Users;
using Renmei.Infrastructure.Auth;
using Renmei.Infrastructure.Persistence;
using Renmei.Infrastructure.Security;
using Renmei.WebApi.Common;
using Renmei.WebApi.Controllers;
using Renmei.WebApi.Services;

namespace Renmei.Architecture.Tests;

public sealed class AuthorizationIntegrationTests
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private sealed class TestApiHost : IAsyncDisposable
    {
        private readonly WebApplication _app;
        public HttpClient Client { get; }
        public IServiceProvider Services => _app.Services;

        private TestApiHost(WebApplication app, HttpClient client)
        {
            _app = app;
            Client = client;
        }

        public static async Task<TestApiHost> StartAsync()
        {
            var signingKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(48));
            var dbName = $"renmei-auth-tests-{Guid.NewGuid()}";

            var builder = WebApplication.CreateBuilder();
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Jwt:Issuer"] = "renmei-api",
                ["Jwt:Audience"] = "renmei-clients",
                ["Jwt:SigningKey"] = signingKey,
                ["Auth:Tokens:AccessTokenMinutes"] = "15",
                ["Auth:Tokens:RefreshTokenDays"] = "7",
                ["Auth:Tokens:ReuseGraceSeconds"] = "10"
            });

            builder.Services.AddApplication();
            builder.Services.AddDbContext<ApplicationDbContext>(o => o.UseInMemoryDatabase(dbName));
            builder.Services.AddScoped<IApplicationDbContext>(sp => sp.GetRequiredService<ApplicationDbContext>());
            builder.Services.Configure<PasswordHasherOptions>(o => o.IterationCount = 10_000);
            builder.Services.AddSingleton<Renmei.Application.Abstractions.IPasswordHasher, IdentityPasswordHasher>();
            builder.Services.AddSingleton(TimeProvider.System);
            builder.Services.AddOptions<Renmei.Application.Features.Auth.TokenOptions>()
                .Bind(builder.Configuration.GetSection("Auth:Tokens"));
            builder.Services.AddOptions<JwtOptions>()
                .Bind(builder.Configuration.GetSection("Jwt"));
            builder.Services.AddSingleton<IAccessTokenGenerator, JwtAccessTokenGenerator>();
            builder.Services.AddScoped<IRefreshTokenStore, RefreshTokenStore>();

            builder.Services.AddProblemDetails();
            builder.Services.AddControllers()
                .AddApplicationPart(typeof(AuthController).Assembly)
                .AddJsonOptions(o => o.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()));
            builder.Services.AddHttpContextAccessor();
            builder.Services.AddScoped<ICurrentUser, CurrentUser>();
            builder.Services.AddRenmeiAuthentication(builder.Configuration);
            builder.Services.AddRenmeiAuthorization();

            var app = builder.Build();
            app.UseExceptionHandler();
            app.UseStatusCodePages();
            app.UseAuthentication();
            app.UseAuthorization();
            app.MapControllers();

            await app.StartAsync();

            using (var scope = app.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
                await db.Database.EnsureCreatedAsync();
            }

            var client = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };
            return new TestApiHost(app, client);
        }

        public async Task<User> SeedUserAsync(string email, string password, params int[] roleIds)
        {
            using var scope = _app.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var hasher = scope.ServiceProvider.GetRequiredService<Renmei.Application.Abstractions.IPasswordHasher>();

            var user = new User(email, hasher.Hash(password), email, DateTime.UtcNow, emailConfirmed: true);
            foreach (var roleId in roleIds)
            {
                user.AddRole(roleId);
            }

            db.Users.Add(user);
            await db.SaveChangesAsync();
            return user;
        }

        public async ValueTask DisposeAsync()
        {
            Client.Dispose();
            await _app.StopAsync();
            await _app.DisposeAsync();
        }
    }

    private static async Task<AuthResponseDto> LoginAsync(HttpClient client, string email, string password)
    {
        var resp = await client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(email, password));
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        var body = await resp.Content.ReadFromJsonAsync<AuthResponseDto>(JsonOptions);
        Assert.NotNull(body);
        Assert.False(string.IsNullOrWhiteSpace(body.AccessToken));
        Assert.False(string.IsNullOrWhiteSpace(body.RefreshToken));
        return body;
    }

    private static HttpRequestMessage WithBearer(HttpMethod method, string url, string accessToken, HttpContent? content = null)
    {
        var req = new HttpRequestMessage(method, url) { Content = content };
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        return req;
    }

    [Theory]
    [Trait("Requirement", "NFR-002")]
    [InlineData("/api/v1/kanji")]
    [InlineData("/api/v1/me")]
    [InlineData("/api/v1/admin/kanji")]
    [InlineData("/api/v1/admin/users")]
    public async Task Protected_endpoints_return_401_when_unauthenticated(string path)
    {
        await using var host = await TestApiHost.StartAsync();

        var response = await host.Client.GetAsync(path);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    [Trait("Requirement", "FR-001")]
    [Trait("Requirement", "NFR-002")]
    public async Task Login_and_role_policies_enforce_User_EditorOrAdmin_and_AdminOnly_matrix()
    {
        await using var host = await TestApiHost.StartAsync();
        const string password = "StrongPassword#2026";

        await host.SeedUserAsync("learner@renmei.vn", password, RoleIds.User);
        await host.SeedUserAsync("editor@renmei.vn", password, RoleIds.User, RoleIds.Editor);
        await host.SeedUserAsync("admin@renmei.vn", password, RoleIds.Admin);

        var learnerAuth = await LoginAsync(host.Client, "learner@renmei.vn", password);
        var editorAuth = await LoginAsync(host.Client, "editor@renmei.vn", password);
        var adminAuth = await LoginAsync(host.Client, "admin@renmei.vn", password);

        // User: allowed on learner endpoints, 403 Forbidden on both EditorOrAdmin and AdminOnly
        Assert.Equal(
            HttpStatusCode.OK,
            (await host.Client.SendAsync(WithBearer(HttpMethod.Get, "/api/v1/kanji", learnerAuth.AccessToken))).StatusCode);
        Assert.Equal(
            HttpStatusCode.OK,
            (await host.Client.SendAsync(WithBearer(HttpMethod.Get, "/api/v1/me", learnerAuth.AccessToken))).StatusCode);
        Assert.Equal(
            HttpStatusCode.Forbidden,
            (await host.Client.SendAsync(WithBearer(HttpMethod.Get, "/api/v1/admin/kanji", learnerAuth.AccessToken))).StatusCode);
        Assert.Equal(
            HttpStatusCode.Forbidden,
            (await host.Client.SendAsync(WithBearer(HttpMethod.Get, "/api/v1/admin/users", learnerAuth.AccessToken))).StatusCode);

        // Editor: allowed on EditorOrAdmin (/admin/kanji), 403 Forbidden on AdminOnly (/admin/users)
        Assert.Equal(
            HttpStatusCode.OK,
            (await host.Client.SendAsync(WithBearer(HttpMethod.Get, "/api/v1/admin/kanji", editorAuth.AccessToken))).StatusCode);
        Assert.Equal(
            HttpStatusCode.Forbidden,
            (await host.Client.SendAsync(WithBearer(HttpMethod.Get, "/api/v1/admin/users", editorAuth.AccessToken))).StatusCode);

        // Admin: allowed on both EditorOrAdmin (/admin/kanji) and AdminOnly (/admin/users)
        Assert.Equal(
            HttpStatusCode.OK,
            (await host.Client.SendAsync(WithBearer(HttpMethod.Get, "/api/v1/admin/kanji", adminAuth.AccessToken))).StatusCode);
        Assert.Equal(
            HttpStatusCode.OK,
            (await host.Client.SendAsync(WithBearer(HttpMethod.Get, "/api/v1/admin/users", adminAuth.AccessToken))).StatusCode);
    }

    [Fact]
    [Trait("Requirement", "FR-011")]
    public async Task Admin_cannot_lock_self_or_change_own_roles_over_http()
    {
        await using var host = await TestApiHost.StartAsync();
        const string password = "StrongPassword#2026";
        var admin = await host.SeedUserAsync("admin@renmei.vn", password, RoleIds.Admin);
        var adminAuth = await LoginAsync(host.Client, "admin@renmei.vn", password);

        var selfLockResp = await host.Client.SendAsync(WithBearer(
            HttpMethod.Patch,
            $"/api/v1/admin/users/{admin.Id}/status",
            adminAuth.AccessToken,
            JsonContent.Create(new { status = "Locked" })));

        Assert.Equal(HttpStatusCode.Conflict, selfLockResp.StatusCode);
        var lockProblem = await selfLockResp.Content.ReadFromJsonAsync<ProblemDetails>(JsonOptions);
        Assert.NotNull(lockProblem);
        Assert.Equal("admin-self-lock-forbidden", lockProblem.Type);

        var selfRolesResp = await host.Client.SendAsync(WithBearer(
            HttpMethod.Put,
            $"/api/v1/admin/users/{admin.Id}/roles",
            adminAuth.AccessToken,
            JsonContent.Create(new UpdateUserRolesRequest([RoleIds.User]))));

        Assert.Equal(HttpStatusCode.Conflict, selfRolesResp.StatusCode);
        var rolesProblem = await selfRolesResp.Content.ReadFromJsonAsync<ProblemDetails>(JsonOptions);
        Assert.NotNull(rolesProblem);
        Assert.Equal("admin-self-role-change-forbidden", rolesProblem.Type);
    }

    [Fact]
    [Trait("Requirement", "FR-011")]
    [Trait("Requirement", "NFR-002")]
    public async Task Admin_granting_Editor_role_applies_at_next_token_refresh_and_locking_revokes_refresh_tokens()
    {
        await using var host = await TestApiHost.StartAsync();
        const string password = "StrongPassword#2026";
        await host.SeedUserAsync("admin@renmei.vn", password, RoleIds.Admin);
        var learner = await host.SeedUserAsync("learner@renmei.vn", password, RoleIds.User);

        var adminAuth = await LoginAsync(host.Client, "admin@renmei.vn", password);
        var learnerInitialAuth = await LoginAsync(host.Client, "learner@renmei.vn", password);

        // Initially learner gets 403 on EditorOrAdmin
        Assert.Equal(
            HttpStatusCode.Forbidden,
            (await host.Client.SendAsync(WithBearer(HttpMethod.Get, "/api/v1/admin/kanji", learnerInitialAuth.AccessToken))).StatusCode);

        // Admin grants Editor role
        var grantResp = await host.Client.SendAsync(WithBearer(
            HttpMethod.Put,
            $"/api/v1/admin/users/{learner.Id}/roles",
            adminAuth.AccessToken,
            JsonContent.Create(new UpdateUserRolesRequest([RoleIds.User, RoleIds.Editor]))));
        Assert.Equal(HttpStatusCode.OK, grantResp.StatusCode);

        // Learner refreshes token -> new JWT immediately satisfies EditorOrAdmin policy
        var refreshResp = await host.Client.PostAsJsonAsync(
            "/api/v1/auth/refresh",
            new RefreshRequest(learnerInitialAuth.RefreshToken));
        Assert.Equal(HttpStatusCode.OK, refreshResp.StatusCode);
        var learnerRefreshedAuth = (await refreshResp.Content.ReadFromJsonAsync<AuthResponseDto>(JsonOptions))!;

        Assert.Equal(
            HttpStatusCode.OK,
            (await host.Client.SendAsync(WithBearer(HttpMethod.Get, "/api/v1/admin/kanji", learnerRefreshedAuth.AccessToken))).StatusCode);
        Assert.Equal(
            HttpStatusCode.Forbidden,
            (await host.Client.SendAsync(WithBearer(HttpMethod.Get, "/api/v1/admin/users", learnerRefreshedAuth.AccessToken))).StatusCode);

        // Admin locks learner -> revokes active refresh tokens and blocks login
        var lockResp = await host.Client.SendAsync(WithBearer(
            HttpMethod.Patch,
            $"/api/v1/admin/users/{learner.Id}/status",
            adminAuth.AccessToken,
            JsonContent.Create(new { status = "Locked" })));
        Assert.Equal(HttpStatusCode.OK, lockResp.StatusCode);

        var refreshAfterLock = await host.Client.PostAsJsonAsync(
            "/api/v1/auth/refresh",
            new RefreshRequest(learnerRefreshedAuth.RefreshToken));
        Assert.Equal(HttpStatusCode.Unauthorized, refreshAfterLock.StatusCode);

        var loginAfterLock = await host.Client.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginRequest("learner@renmei.vn", password));
        Assert.Equal(HttpStatusCode.Forbidden, loginAfterLock.StatusCode);
    }
}
