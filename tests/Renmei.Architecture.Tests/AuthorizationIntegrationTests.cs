using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Renmei.Application.Features.Auth;
using Renmei.Application.Features.UserAdmin;
using Renmei.Architecture.Tests.Support;
using Renmei.Domain.Users;

namespace Renmei.Architecture.Tests;

public sealed class AuthorizationIntegrationTests
{
    [Theory]
    [Trait("Requirement", "NFR-002")]
    [InlineData("/api/v1/kanji")]
    [InlineData("/api/v1/me")]
    [InlineData("/api/v1/queue/today")]
    [InlineData("/api/v1/admin/kanji")]
    [InlineData("/api/v1/admin/users")]
    public async Task Protected_endpoints_return_401_when_unauthenticated(string path)
    {
        await using var host = await TestWebApiHost.StartAsync();

        var response = await host.Client.GetAsync(path);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    [Trait("Requirement", "FR-001")]
    [Trait("Requirement", "NFR-002")]
    public async Task Login_and_role_policies_enforce_User_EditorOrAdmin_and_AdminOnly_matrix()
    {
        await using var host = await TestWebApiHost.StartAsync();
        const string password = "StrongPassword#2026";

        await host.SeedUserAsync("learner@renmei.vn", password, RoleIds.User);
        await host.SeedUserAsync("editor@renmei.vn", password, RoleIds.User, RoleIds.Editor);
        await host.SeedUserAsync("admin@renmei.vn", password, RoleIds.Admin);

        var learnerAuth = await host.LoginAsync("learner@renmei.vn", password);
        var editorAuth = await host.LoginAsync("editor@renmei.vn", password);
        var adminAuth = await host.LoginAsync("admin@renmei.vn", password);

        Assert.Equal(
            HttpStatusCode.OK,
            (await host.Client.SendAsync(TestWebApiHost.WithBearer(HttpMethod.Get, "/api/v1/kanji", learnerAuth.AccessToken))).StatusCode);
        Assert.Equal(
            HttpStatusCode.OK,
            (await host.Client.SendAsync(TestWebApiHost.WithBearer(HttpMethod.Get, "/api/v1/me", learnerAuth.AccessToken))).StatusCode);
        Assert.Equal(
            HttpStatusCode.Forbidden,
            (await host.Client.SendAsync(TestWebApiHost.WithBearer(HttpMethod.Get, "/api/v1/admin/kanji", learnerAuth.AccessToken))).StatusCode);
        Assert.Equal(
            HttpStatusCode.Forbidden,
            (await host.Client.SendAsync(TestWebApiHost.WithBearer(HttpMethod.Get, "/api/v1/admin/users", learnerAuth.AccessToken))).StatusCode);

        Assert.Equal(
            HttpStatusCode.OK,
            (await host.Client.SendAsync(TestWebApiHost.WithBearer(HttpMethod.Get, "/api/v1/admin/kanji", editorAuth.AccessToken))).StatusCode);
        Assert.Equal(
            HttpStatusCode.Forbidden,
            (await host.Client.SendAsync(TestWebApiHost.WithBearer(HttpMethod.Get, "/api/v1/admin/users", editorAuth.AccessToken))).StatusCode);

        Assert.Equal(
            HttpStatusCode.OK,
            (await host.Client.SendAsync(TestWebApiHost.WithBearer(HttpMethod.Get, "/api/v1/admin/kanji", adminAuth.AccessToken))).StatusCode);
        Assert.Equal(
            HttpStatusCode.OK,
            (await host.Client.SendAsync(TestWebApiHost.WithBearer(HttpMethod.Get, "/api/v1/admin/users", adminAuth.AccessToken))).StatusCode);
    }

    [Fact]
    [Trait("Requirement", "FR-011")]
    public async Task Admin_cannot_lock_self_or_change_own_roles_over_http()
    {
        await using var host = await TestWebApiHost.StartAsync();
        const string password = "StrongPassword#2026";
        var admin = await host.SeedUserAsync("admin@renmei.vn", password, RoleIds.Admin);
        var adminAuth = await host.LoginAsync("admin@renmei.vn", password);

        var selfLockResp = await host.Client.SendAsync(TestWebApiHost.WithBearer(
            HttpMethod.Patch,
            $"/api/v1/admin/users/{admin.Id}/status",
            adminAuth.AccessToken,
            JsonContent.Create(new { status = "Locked" })));

        Assert.Equal(HttpStatusCode.Conflict, selfLockResp.StatusCode);
        var lockProblem = await selfLockResp.Content.ReadFromJsonAsync<ProblemDetails>(TestWebApiHost.JsonOptions);
        Assert.NotNull(lockProblem);
        Assert.Equal("admin-self-lock-forbidden", lockProblem.Type);

        var selfRolesResp = await host.Client.SendAsync(TestWebApiHost.WithBearer(
            HttpMethod.Put,
            $"/api/v1/admin/users/{admin.Id}/roles",
            adminAuth.AccessToken,
            JsonContent.Create(new UpdateUserRolesRequest([RoleIds.User]))));

        Assert.Equal(HttpStatusCode.Conflict, selfRolesResp.StatusCode);
        var rolesProblem = await selfRolesResp.Content.ReadFromJsonAsync<ProblemDetails>(TestWebApiHost.JsonOptions);
        Assert.NotNull(rolesProblem);
        Assert.Equal("admin-self-role-change-forbidden", rolesProblem.Type);

        var selfAdminDeleteResp = await host.Client.SendAsync(TestWebApiHost.WithBearer(
            HttpMethod.Delete,
            $"/api/v1/admin/users/{admin.Id}",
            adminAuth.AccessToken));

        Assert.Equal(HttpStatusCode.Conflict, selfAdminDeleteResp.StatusCode);
        var adminDeleteProblem = await selfAdminDeleteResp.Content.ReadFromJsonAsync<ProblemDetails>(TestWebApiHost.JsonOptions);
        Assert.NotNull(adminDeleteProblem);
        Assert.Equal("admin-self-delete-forbidden", adminDeleteProblem.Type);

        var selfMeDeleteResp = await host.Client.SendAsync(TestWebApiHost.WithBearer(
            HttpMethod.Delete,
            "/api/v1/me",
            adminAuth.AccessToken));

        Assert.Equal(HttpStatusCode.Conflict, selfMeDeleteResp.StatusCode);
        var meDeleteProblem = await selfMeDeleteResp.Content.ReadFromJsonAsync<ProblemDetails>(TestWebApiHost.JsonOptions);
        Assert.NotNull(meDeleteProblem);
        Assert.Equal("admin-self-delete-forbidden", meDeleteProblem.Type);
    }

    [Fact]
    [Trait("Requirement", "FR-011")]
    [Trait("Requirement", "FR-013")]
    public async Task Admin_users_filtering_unlock_and_soft_delete_revoke_refresh_tokens_over_http()
    {
        await using var host = await TestWebApiHost.StartAsync();
        const string password = "StrongPassword#2026";
        await host.SeedUserAsync("admin@renmei.vn", password, RoleIds.Admin);
        var learnerA = await host.SeedUserAsync("violator@renmei.vn", password, RoleIds.User);
        var learnerB = await host.SeedUserAsync("selfdelete@renmei.vn", password, RoleIds.User);

        var adminAuth = await host.LoginAsync("admin@renmei.vn", password);
        var learnerAAuth = await host.LoginAsync("violator@renmei.vn", password);
        var learnerBAuth = await host.LoginAsync("selfdelete@renmei.vn", password);

        // 1. Khóa rồi lọc danh sách trạng thái Locked + từ khóa violator
        var lockResp = await host.Client.SendAsync(TestWebApiHost.WithBearer(
            HttpMethod.Patch,
            $"/api/v1/admin/users/{learnerA.Id}/status",
            adminAuth.AccessToken,
            JsonContent.Create(new { status = "Locked" })));
        Assert.Equal(HttpStatusCode.OK, lockResp.StatusCode);

        var filteredResp = await host.Client.SendAsync(TestWebApiHost.WithBearer(
            HttpMethod.Get,
            "/api/v1/admin/users?status=Locked&role=User&q=violator",
            adminAuth.AccessToken));
        Assert.Equal(HttpStatusCode.OK, filteredResp.StatusCode);
        using (var doc = JsonDocument.Parse(await filteredResp.Content.ReadAsStringAsync()))
        {
            Assert.Equal(1, doc.RootElement.GetProperty("totalItems").GetInt32());
            Assert.Equal("Locked", doc.RootElement.GetProperty("items")[0].GetProperty("status").GetString());
        }

        // Refresh Token cũ của learnerA đã bị thu hồi ngay khi khóa (AC-01)
        var refreshWhileLocked = await host.Client.PostAsJsonAsync(
            "/api/v1/auth/refresh",
            new RefreshRequest(learnerAAuth.RefreshToken));
        Assert.Equal(HttpStatusCode.Unauthorized, refreshWhileLocked.StatusCode);

        // 2. Mở khóa -> learnerA đăng nhập lại được bình thường, sau đó Admin xóa mềm qua DELETE /api/v1/admin/users/{id}
        var unlockResp = await host.Client.SendAsync(TestWebApiHost.WithBearer(
            HttpMethod.Patch,
            $"/api/v1/admin/users/{learnerA.Id}/status",
            adminAuth.AccessToken,
            JsonContent.Create(new { status = "Active" })));
        Assert.Equal(HttpStatusCode.OK, unlockResp.StatusCode);

        var reloginA = await host.LoginAsync("violator@renmei.vn", password);
        var adminDeleteResp = await host.Client.SendAsync(TestWebApiHost.WithBearer(
            HttpMethod.Delete,
            $"/api/v1/admin/users/{learnerA.Id}",
            adminAuth.AccessToken));
        Assert.Equal(HttpStatusCode.OK, adminDeleteResp.StatusCode);

        var refreshAfterAdminDelete = await host.Client.PostAsJsonAsync(
            "/api/v1/auth/refresh",
            new RefreshRequest(reloginA.RefreshToken));
        Assert.Equal(HttpStatusCode.Unauthorized, refreshAfterAdminDelete.StatusCode);

        // 3. Học viên thường (không phải Admin) tự xóa qua DELETE /api/v1/me -> 202 Accepted + thu hồi Refresh Token
        var learnerSelfDeleteResp = await host.Client.SendAsync(TestWebApiHost.WithBearer(
            HttpMethod.Delete,
            "/api/v1/me",
            learnerBAuth.AccessToken));
        Assert.Equal(HttpStatusCode.Accepted, learnerSelfDeleteResp.StatusCode);

        var refreshAfterSelfDelete = await host.Client.PostAsJsonAsync(
            "/api/v1/auth/refresh",
            new RefreshRequest(learnerBAuth.RefreshToken));
        Assert.Equal(HttpStatusCode.Unauthorized, refreshAfterSelfDelete.StatusCode);
    }

    [Fact]
    [Trait("Requirement", "FR-011")]
    [Trait("Requirement", "NFR-002")]
    public async Task Admin_granting_Editor_role_applies_at_next_token_refresh_and_locking_revokes_refresh_tokens()
    {
        await using var host = await TestWebApiHost.StartAsync();
        const string password = "StrongPassword#2026";
        await host.SeedUserAsync("admin@renmei.vn", password, RoleIds.Admin);
        var learner = await host.SeedUserAsync("learner@renmei.vn", password, RoleIds.User);

        var adminAuth = await host.LoginAsync("admin@renmei.vn", password);
        var learnerInitialAuth = await host.LoginAsync("learner@renmei.vn", password);

        Assert.Equal(
            HttpStatusCode.Forbidden,
            (await host.Client.SendAsync(TestWebApiHost.WithBearer(HttpMethod.Get, "/api/v1/admin/kanji", learnerInitialAuth.AccessToken))).StatusCode);

        var grantResp = await host.Client.SendAsync(TestWebApiHost.WithBearer(
            HttpMethod.Put,
            $"/api/v1/admin/users/{learner.Id}/roles",
            adminAuth.AccessToken,
            JsonContent.Create(new UpdateUserRolesRequest([RoleIds.User, RoleIds.Editor]))));
        Assert.Equal(HttpStatusCode.OK, grantResp.StatusCode);

        var refreshResp = await host.Client.PostAsJsonAsync(
            "/api/v1/auth/refresh",
            new RefreshRequest(learnerInitialAuth.RefreshToken));
        Assert.Equal(HttpStatusCode.OK, refreshResp.StatusCode);
        var learnerRefreshedAuth = (await refreshResp.Content.ReadFromJsonAsync<AuthResponseDto>(TestWebApiHost.JsonOptions))!;

        Assert.Equal(
            HttpStatusCode.OK,
            (await host.Client.SendAsync(TestWebApiHost.WithBearer(HttpMethod.Get, "/api/v1/admin/kanji", learnerRefreshedAuth.AccessToken))).StatusCode);
        Assert.Equal(
            HttpStatusCode.Forbidden,
            (await host.Client.SendAsync(TestWebApiHost.WithBearer(HttpMethod.Get, "/api/v1/admin/users", learnerRefreshedAuth.AccessToken))).StatusCode);

        var lockResp = await host.Client.SendAsync(TestWebApiHost.WithBearer(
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

    [Fact]
    [Trait("Requirement", "FR-001")]
    [Trait("Requirement", "NFR-002")]
    public async Task Invalid_login_returns_401_for_wrong_password_and_unknown_email_and_400_for_empty_payload()
    {
        await using var host = await TestWebApiHost.StartAsync();
        const string password = "StrongPassword#2026";
        await host.SeedUserAsync("learner@renmei.vn", password, RoleIds.User);

        var wrongPasswordResp = await host.Client.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginRequest("learner@renmei.vn", "WrongPassword#999"));
        Assert.Equal(HttpStatusCode.Unauthorized, wrongPasswordResp.StatusCode);
        var wrongPasswordProblem = await wrongPasswordResp.Content.ReadFromJsonAsync<ProblemDetails>(TestWebApiHost.JsonOptions);
        Assert.NotNull(wrongPasswordProblem);
        Assert.Equal("auth-invalid-credentials", wrongPasswordProblem.Type);
        Assert.Equal("Invalid email or password.", wrongPasswordProblem.Title);

        var unknownEmailResp = await host.Client.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginRequest("unknown@renmei.vn", password));
        Assert.Equal(HttpStatusCode.Unauthorized, unknownEmailResp.StatusCode);
        var unknownEmailProblem = await unknownEmailResp.Content.ReadFromJsonAsync<ProblemDetails>(TestWebApiHost.JsonOptions);
        Assert.NotNull(unknownEmailProblem);
        Assert.Equal(wrongPasswordProblem.Type, unknownEmailProblem.Type);
        Assert.Equal(wrongPasswordProblem.Title, unknownEmailProblem.Title);

        var emptyPayloadResp = await host.Client.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginRequest("", ""));
        Assert.Equal(HttpStatusCode.BadRequest, emptyPayloadResp.StatusCode);
    }

    [Fact]
    [Trait("Requirement", "NFR-002")]
    public async Task Expired_or_alg_none_access_tokens_return_401_while_within_clock_skew_succeeds()
    {
        await using var host = await TestWebApiHost.StartAsync();
        const string password = "StrongPassword#2026";
        var learner = await host.SeedUserAsync("learner@renmei.vn", password, RoleIds.User);
        var nowUtc = DateTime.UtcNow;

        var expiredToken = host.CreateCustomAccessToken(
            learner.Id,
            nowUtc.AddMinutes(-25),
            nowUtc.AddMinutes(-10),
            RoleNames.User);

        var meExpiredResp = await host.Client.SendAsync(TestWebApiHost.WithBearer(HttpMethod.Get, "/api/v1/me", expiredToken));
        Assert.Equal(HttpStatusCode.Unauthorized, meExpiredResp.StatusCode);
        var wwwAuth = meExpiredResp.Headers.WwwAuthenticate.ToString();
        Assert.Contains("Bearer", wwwAuth, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("invalid_token", wwwAuth, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("expired", wwwAuth, StringComparison.OrdinalIgnoreCase);

        var kanjiExpiredResp = await host.Client.SendAsync(TestWebApiHost.WithBearer(HttpMethod.Get, "/api/v1/kanji", expiredToken));
        Assert.Equal(HttpStatusCode.Unauthorized, kanjiExpiredResp.StatusCode);

        var skewToken = host.CreateCustomAccessToken(
            learner.Id,
            nowUtc.AddMinutes(-15),
            nowUtc.AddSeconds(-10),
            RoleNames.User);
        var meSkewResp = await host.Client.SendAsync(TestWebApiHost.WithBearer(HttpMethod.Get, "/api/v1/me", skewToken));
        Assert.Equal(HttpStatusCode.OK, meSkewResp.StatusCode);

        static string Base64Url(string json)
            => Convert.ToBase64String(Encoding.UTF8.GetBytes(json))
                .TrimEnd('=')
                .Replace('+', '-')
                .Replace('/', '_');

        var algNoneToken = $"{Base64Url("{\"alg\":\"none\",\"typ\":\"JWT\"}")}.{Base64Url($"{{\"sub\":\"{learner.Id}\",\"role\":\"Admin\"}}")}.";
        var algNoneResp = await host.Client.SendAsync(TestWebApiHost.WithBearer(HttpMethod.Get, "/api/v1/me", algNoneToken));
        Assert.Equal(HttpStatusCode.Unauthorized, algNoneResp.StatusCode);

        var auth = await host.LoginAsync("learner@renmei.vn", password);
        var logoutResp = await host.Client.SendAsync(TestWebApiHost.WithBearer(
            HttpMethod.Post,
            "/api/v1/auth/logout",
            auth.AccessToken,
            JsonContent.Create(new RefreshRequest(auth.RefreshToken))));
        Assert.Equal(HttpStatusCode.NoContent, logoutResp.StatusCode);

        var refreshRevokedResp = await host.Client.PostAsJsonAsync(
            "/api/v1/auth/refresh",
            new RefreshRequest(auth.RefreshToken));
        Assert.Equal(HttpStatusCode.Unauthorized, refreshRevokedResp.StatusCode);
    }

    [Fact]
    [Trait("Requirement", "FR-001")]
    [Trait("Requirement", "NFR-002")]
    public void Postman_auth_collection_and_environment_are_valid_json_use_api_v1_and_contain_no_secrets()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Renmei.Backend.slnx")))
        {
            dir = dir.Parent;
        }

        Assert.NotNull(dir);
        var collectionPath = Path.Combine(dir.FullName, "tests", "Postman", "Renmei.Auth.postman_collection.json");
        var envPath = Path.Combine(dir.FullName, "tests", "Postman", "Renmei.Local.postman_environment.json");

        Assert.True(File.Exists(collectionPath));
        Assert.True(File.Exists(envPath));

        using var collectionDoc = JsonDocument.Parse(File.ReadAllText(collectionPath));
        var folders = collectionDoc.RootElement.GetProperty("item").EnumerateArray().ToList();
        Assert.Equal(3, folders.Count);

        var requests = folders.SelectMany(f => f.GetProperty("item").EnumerateArray()).ToList();
        Assert.Equal(14, requests.Count);

        foreach (var req in requests)
        {
            var rawUrl = req.GetProperty("request").GetProperty("url").GetProperty("raw").GetString();
            Assert.NotNull(rawUrl);
            Assert.StartsWith("{{baseUrl}}/api/v1/", rawUrl, StringComparison.Ordinal);
        }

        foreach (var variable in collectionDoc.RootElement.GetProperty("variable").EnumerateArray())
        {
            if (variable.GetProperty("key").GetString() == "jwtSigningKey")
            {
                Assert.Equal(string.Empty, variable.GetProperty("value").GetString());
            }
        }

        using var envDoc = JsonDocument.Parse(File.ReadAllText(envPath));
        foreach (var entry in envDoc.RootElement.GetProperty("values").EnumerateArray())
        {
            if (entry.GetProperty("key").GetString() == "jwtSigningKey")
            {
                Assert.Equal(string.Empty, entry.GetProperty("value").GetString());
            }
        }
    }
}
