using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Renmei.Application.Features.Auth;
using Renmei.Domain.Enums;
using Renmei.Domain.Users;
using Renmei.Infrastructure.Persistence;
using Renmei.Integration.Tests.Infrastructure;

namespace Renmei.Integration.Tests.Auth;

[Collection(SqlServerIntegrationCollection.CollectionName)]
public sealed class AuthSqlServerIntegrationTests(SqlServerDatabaseFixture fixture)
{
    private const string StrongPassword = "RenmeiSqlUser#2026";
    private static readonly DateTimeOffset BaseClock = new(2026, 12, 20, 8, 0, 0, TimeSpan.Zero);

    [Fact]
    [Trait("Category", "SqlServerIntegration")]
    [Trait("Requirement", "FR-001")]
    [Trait("Requirement", "NFR-002")]
    public async Task Auth_register_login_me_token_expiry_refresh_rotation_and_logout_execute_against_real_SqlServer()
    {
        await fixture.ResetDatabaseStateAsync(BaseClock);
        using var client = fixture.Factory.CreateClient();

        // 0. Xác nhận EF Core kết nối đúng SQL Server thật và đã áp dụng đủ toàn bộ Migrations + Seed Roles
        using (var verifyScope = fixture.Factory.Services.CreateScope())
        {
            var db = verifyScope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            Assert.True(db.Database.IsSqlServer());
            var appliedMigrations = (await db.Database.GetAppliedMigrationsAsync()).ToList();
            Assert.True(appliedMigrations.Count >= 7);
            Assert.Equal(3, await db.Roles.CountAsync());
        }

        // 1. Đăng ký tài khoản mới + kiểm tra ràng buộc UNIQUE filtered index IX_Users_Email trên SQL Server
        using var regResp = await client.PostAsJsonAsync(
            "/api/v1/auth/register",
            new RegisterRequest("auth.sql@renmei.vn", StrongPassword, "Học Viên SQL", "Asia/Ho_Chi_Minh"));
        Assert.Equal(HttpStatusCode.Created, regResp.StatusCode);

        using var dupResp = await client.PostAsJsonAsync(
            "/api/v1/auth/register",
            new RegisterRequest("AUTH.SQL@renmei.vn", StrongPassword, "Trùng Email", "Asia/Ho_Chi_Minh"));
        Assert.Equal(HttpStatusCode.Conflict, dupResp.StatusCode);
        var dupProblem = await dupResp.Content.ReadFromJsonAsync<ProblemDetails>(RenmeiWebApplicationFactory.JsonOptions);
        Assert.Equal("auth-email-taken", dupProblem!.Type);

        // 2. Đăng nhập sai mật khẩu -> 401 auth-invalid-credentials
        using var wrongPwResp = await client.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginRequest("auth.sql@renmei.vn", "WrongPassword#000"));
        Assert.Equal(HttpStatusCode.Unauthorized, wrongPwResp.StatusCode);

        // 3. Đăng nhập đúng -> cấp JWT AccessToken + RefreshToken lưu băm SHA-256 chuẩn UTC trong SQL Server
        var initialAuth = await fixture.Factory.LoginAsync(client, "auth.sql@renmei.vn", StrongPassword);
        Assert.Equal("Asia/Ho_Chi_Minh", initialAuth.User.TimeZone);
        Assert.Equal(["User"], initialAuth.User.Roles);

        using (var meOk = await client.SendAsync(RenmeiWebApplicationFactory.WithBearer(
                   HttpMethod.Get,
                   "/api/v1/me",
                   initialAuth.AccessToken)))
        {
            Assert.Equal(HttpStatusCode.OK, meOk.StatusCode);
            var profile = await meOk.Content.ReadFromJsonAsync<UserProfileDto>(RenmeiWebApplicationFactory.JsonOptions);
            Assert.Equal(initialAuth.User.Id, profile!.Id);
            Assert.Equal("auth.sql@renmei.vn", profile.Email);
        }

        Guid initialFamilyId;
        using (var tokenScope = fixture.Factory.Services.CreateScope())
        {
            var db = tokenScope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var storedToken = await db.RefreshTokens.AsNoTracking().SingleAsync(t => t.UserId == initialAuth.User.Id);
            Assert.NotEqual(initialAuth.RefreshToken, storedToken.TokenHash);
            Assert.Equal(DateTimeKind.Utc, storedToken.CreatedAt.Kind);
            Assert.Equal(DateTimeKind.Utc, storedToken.ExpiresAt.Kind);
            Assert.Null(storedToken.RevokedAt);
            initialFamilyId = storedToken.TokenFamilyId;
        }

        // 4. Tua đồng hồ +16 phút (vượt quá AccessTokenMinutes 15m + ClockSkew 30s) -> AccessToken hết hạn trả 401
        fixture.Factory.Clock.Advance(TimeSpan.FromMinutes(16));
        using (var meExpired = await client.SendAsync(RenmeiWebApplicationFactory.WithBearer(
                   HttpMethod.Get,
                   "/api/v1/me",
                   initialAuth.AccessToken)))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, meExpired.StatusCode);
        }

        // 5. Xoay vòng bằng Refresh Token -> ExecuteUpdateAsync thu hồi bản cũ trên SQL Server, cấp cặp mới giữ nguyên TokenFamilyId
        using var refreshResp = await client.PostAsJsonAsync(
            "/api/v1/auth/refresh",
            new RefreshRequest(initialAuth.RefreshToken));
        Assert.Equal(HttpStatusCode.OK, refreshResp.StatusCode);
        var rotatedAuth = (await refreshResp.Content.ReadFromJsonAsync<AuthResponseDto>(RenmeiWebApplicationFactory.JsonOptions))!;
        Assert.NotEqual(initialAuth.RefreshToken, rotatedAuth.RefreshToken);

        using (var rotatedScope = fixture.Factory.Services.CreateScope())
        {
            var db = rotatedScope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var userTokens = await db.RefreshTokens
                .AsNoTracking()
                .Where(t => t.UserId == initialAuth.User.Id)
                .OrderBy(t => t.CreatedAt)
                .ToListAsync();

            Assert.Equal(2, userTokens.Count);
            Assert.All(userTokens, t => Assert.Equal(initialFamilyId, t.TokenFamilyId));
            Assert.NotNull(userTokens[0].RevokedAt);
            Assert.Null(userTokens[1].RevokedAt);
        }

        // 6. Đăng xuất -> thu hồi Refresh Token hiện hành, gọi refresh lại bị chặn 401
        using var logoutResp = await client.SendAsync(RenmeiWebApplicationFactory.WithBearer(
            HttpMethod.Post,
            "/api/v1/auth/logout",
            rotatedAuth.AccessToken,
            JsonContent.Create(new RefreshRequest(rotatedAuth.RefreshToken))));
        Assert.Equal(HttpStatusCode.NoContent, logoutResp.StatusCode);

        using var refreshAfterLogout = await client.PostAsJsonAsync(
            "/api/v1/auth/refresh",
            new RefreshRequest(rotatedAuth.RefreshToken));
        Assert.Equal(HttpStatusCode.Unauthorized, refreshAfterLogout.StatusCode);
    }

    [Fact]
    [Trait("Category", "SqlServerIntegration")]
    [Trait("Requirement", "FR-001")]
    [Trait("Requirement", "FR-011")]
    [Trait("Requirement", "FR-013")]
    [Trait("Requirement", "NFR-002")]
    public async Task RefreshToken_reuse_detection_and_Admin_Lock_revoke_all_active_SqlServer_tokens_atomically()
    {
        await fixture.ResetDatabaseStateAsync(BaseClock);
        using var client = fixture.Factory.CreateClient();

        // Phần A: Phát hiện tấn công phát lại Refresh Token đã xoay vòng -> thu hồi toàn bộ chuỗi phiên trên SQL Server
        var victimAuth1 = await fixture.Factory.RegisterAndLoginAsync(client, "reuse.sql@renmei.vn", StrongPassword);
        fixture.Factory.Clock.Advance(TimeSpan.FromMinutes(1));

        using var rotateResp = await client.PostAsJsonAsync(
            "/api/v1/auth/refresh",
            new RefreshRequest(victimAuth1.RefreshToken));
        Assert.Equal(HttpStatusCode.OK, rotateResp.StatusCode);
        var victimAuth2 = (await rotateResp.Content.ReadFromJsonAsync<AuthResponseDto>(RenmeiWebApplicationFactory.JsonOptions))!;

        fixture.Factory.Clock.Advance(TimeSpan.FromSeconds(5));

        // Kẻ tấn công gửi lại Refresh Token cũ đã bị xoay vòng -> cả phiên mới victimAuth2 cũng bị thu hồi ngay lập tức
        using var replayOldResp = await client.PostAsJsonAsync(
            "/api/v1/auth/refresh",
            new RefreshRequest(victimAuth1.RefreshToken));
        Assert.Equal(HttpStatusCode.Unauthorized, replayOldResp.StatusCode);

        using var legitimateNextRefresh = await client.PostAsJsonAsync(
            "/api/v1/auth/refresh",
            new RefreshRequest(victimAuth2.RefreshToken));
        Assert.Equal(HttpStatusCode.Unauthorized, legitimateNextRefresh.StatusCode);

        // Phần B: Admin khóa tài khoản vi phạm trong giao dịch SQL Server -> thu hồi toàn bộ Refresh Token active + ghi AuditLogs
        await fixture.Factory.SeedUserAsync("admin.sql@renmei.vn", StrongPassword, roleIds: [RoleIds.Admin]);
        var adminAuth = await fixture.Factory.LoginAsync(client, "admin.sql@renmei.vn", StrongPassword);

        var violatorSession1 = await fixture.Factory.RegisterAndLoginAsync(client, "violator.sql@renmei.vn", StrongPassword);
        var violatorSession2 = await fixture.Factory.LoginAsync(client, "violator.sql@renmei.vn", StrongPassword);

        // Học viên bị chặn 403 Forbidden khi gọi API AdminOnly
        using (var forbiddenAdminCall = await client.SendAsync(RenmeiWebApplicationFactory.WithBearer(
                   HttpMethod.Get,
                   "/api/v1/admin/users",
                   violatorSession1.AccessToken)))
        {
            Assert.Equal(HttpStatusCode.Forbidden, forbiddenAdminCall.StatusCode);
        }

        using var lockResp = await client.SendAsync(RenmeiWebApplicationFactory.WithBearer(
            HttpMethod.Patch,
            $"/api/v1/admin/users/{violatorSession1.User.Id}/status",
            adminAuth.AccessToken,
            JsonContent.Create(new { status = "Locked" })));
        Assert.Equal(HttpStatusCode.OK, lockResp.StatusCode);

        // Cả 2 phiên Refresh Token đang hoạt động trên 2 thiết bị đều bị thu hồi
        foreach (var rt in new[] { violatorSession1.RefreshToken, violatorSession2.RefreshToken })
        {
            using var refreshLocked = await client.PostAsJsonAsync("/api/v1/auth/refresh", new RefreshRequest(rt));
            Assert.Equal(HttpStatusCode.Unauthorized, refreshLocked.StatusCode);
        }

        using var loginLocked = await client.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginRequest("violator.sql@renmei.vn", StrongPassword));
        Assert.Equal(HttpStatusCode.Forbidden, loginLocked.StatusCode);

        using var dbScope = fixture.Factory.Services.CreateScope();
        var db = dbScope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var persistedViolator = await db.Users.AsNoTracking().SingleAsync(u => u.Id == violatorSession1.User.Id);
        Assert.Equal(UserStatus.Locked, persistedViolator.Status);

        var audit = await db.AuditLogs.AsNoTracking().SingleAsync(a => a.EntityId == violatorSession1.User.Id.ToString());
        Assert.Equal("LOCK_USER", audit.Action);
        Assert.Contains("\"revokedRefreshTokens\":2", audit.DetailsJson, StringComparison.Ordinal);
    }
}
