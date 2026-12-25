using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using Renmei.Application.Common;
using Renmei.Application.Features.Auditing;
using Renmei.Application.Features.Auth;
using Renmei.Application.Features.KanjiAdmin;
using Renmei.Application.Features.Learning;
using Renmei.Application.Features.Placement;
using Renmei.Application.Features.Profile;
using Renmei.Application.Features.UserAdmin;
using Renmei.Domain.Enums;
using Renmei.Domain.Users;
using Renmei.Infrastructure.Persistence;
using Renmei.Integration.Tests.Infrastructure;
using Renmei.WebApi.Controllers;

namespace Renmei.Integration.Tests.Authorization;

[Collection(SqlServerIntegrationCollection.CollectionName)]
public sealed class RoleEndpointAuthorizationSqlServerIntegrationTests(SqlServerDatabaseFixture fixture)
{
    private const string StrongPassword = "RenmeiRbacUser#2026";
    private static readonly DateTimeOffset BaseClock = new(2026, 12, 25, 8, 0, 0, TimeSpan.Zero);

    [Fact]
    [Trait("Category", "SqlServerIntegration")]
    [Trait("Requirement", "FR-001")]
    [Trait("Requirement", "FR-002")]
    [Trait("Requirement", "FR-003")]
    [Trait("Requirement", "FR-004")]
    [Trait("Requirement", "FR-005")]
    [Trait("Requirement", "FR-006")]
    [Trait("Requirement", "FR-011")]
    [Trait("Requirement", "NFR-002")]
    public async Task Public_and_authenticated_learner_endpoint_groups_allow_User_Editor_and_Admin_while_rejecting_Anonymous_with_401()
    {
        await fixture.ResetDatabaseStateAsync(BaseClock);
        using var client = fixture.Factory.CreateClient();

        // 0. Chốt kiểm kê toàn bộ Controller trong WebApi để không bỏ sót bất kỳ nhóm endpoint mới nào
        var discoveredControllers = typeof(Program).Assembly
            .GetTypes()
            .Where(t => t is { IsAbstract: false, IsClass: true } && typeof(ControllerBase).IsAssignableFrom(t))
            .Select(t => t.Name)
            .OrderBy(n => n, StringComparer.Ordinal)
            .ToArray();

        var expectedControllers = new[]
        {
            nameof(AdminAuditLogController),
            nameof(AdminKanjiController),
            nameof(AdminUserController),
            nameof(AuthController),
            nameof(KanjiController),
            nameof(LearningController),
            nameof(MeController),
            nameof(PlacementController),
            nameof(QueueController),
            nameof(ReviewController),
            nameof(StatsController),
            nameof(StreakController)
        };
        Assert.Equal(expectedControllers, discoveredControllers);

        var kanjiIds = await fixture.Factory.SeedPublishedKanjiBatchAsync(
            ("日", 5, "NHẬT", "ニチ"),
            ("月", 5, "NGUYỆT", "ゲツ"),
            ("水", 5, "THỦY", "スイ"));

        // 1. Nhóm Public / AllowAnonymous hoạt động không cần Bearer token
        using (var healthResp = await client.GetAsync("/health"))
        {
            Assert.Equal(HttpStatusCode.OK, healthResp.StatusCode);
        }

        using (var anonRegResp = await client.PostAsJsonAsync(
                   "/api/v1/auth/register",
                   new RegisterRequest("public.reg@renmei.vn", StrongPassword, "Đăng Ký Công Khai", "Asia/Ho_Chi_Minh")))
        {
            Assert.Equal(HttpStatusCode.Created, anonRegResp.StatusCode);
        }

        var publicAuth = await fixture.Factory.LoginAsync(client, "public.reg@renmei.vn", StrongPassword);
        using (var anonRefreshResp = await client.PostAsJsonAsync(
                   "/api/v1/auth/refresh",
                   new RefreshRequest(publicAuth.RefreshToken)))
        {
            Assert.Equal(HttpStatusCode.OK, anonRefreshResp.StatusCode);
        }

        // 2. Nhóm [Authorize] (8 controller / 16 endpoint) bắt buộc trả 401 Unauthorized khi gọi ẩn danh
        var anonymousProbes = new (HttpMethod Method, string Url, HttpContent? Body)[]
        {
            (HttpMethod.Get, "/api/v1/me", null),
            (HttpMethod.Patch, "/api/v1/me", JsonContent.Create(new UpdateProfileRequest(DisplayName: "Anon"))),
            (HttpMethod.Put, "/api/v1/me/level", JsonContent.Create(new ChooseLevelRequest(5))),
            (HttpMethod.Delete, "/api/v1/me", null),
            (HttpMethod.Get, "/api/v1/kanji", null),
            (HttpMethod.Get, $"/api/v1/kanji/{kanjiIds[0]}", null),
            (HttpMethod.Post, "/api/v1/placement-test/attempts", null),
            (HttpMethod.Post, $"/api/v1/placement-test/attempts/{Guid.NewGuid()}/submit", JsonContent.Create(new PlacementSubmitRequest([]))),
            (HttpMethod.Post, "/api/v1/placement-test/skip", null),
            (HttpMethod.Get, "/api/v1/queue/today", null),
            (HttpMethod.Post, "/api/v1/learning/start", JsonContent.Create(new StartLearningRequest([kanjiIds[0]]))),
            (HttpMethod.Post, "/api/v1/reviews", JsonContent.Create(new ReviewRequest(Guid.NewGuid(), kanjiIds[0], 4))),
            (HttpMethod.Post, "/api/v1/reviews/batch", JsonContent.Create(new ReviewBatchRequest([new ReviewRequest(Guid.NewGuid(), kanjiIds[0], 4)]))),
            (HttpMethod.Get, "/api/v1/stats/summary", null),
            (HttpMethod.Get, "/api/v1/streak", null),
            (HttpMethod.Post, "/api/v1/auth/logout", JsonContent.Create(new RefreshRequest("dummy-refresh-token")))
        };

        foreach (var (method, url, body) in anonymousProbes)
        {
            using var req = new HttpRequestMessage(method, url) { Content = body };
            using var resp = await client.SendAsync(req);
            Assert.True(
                resp.StatusCode == HttpStatusCode.Unauthorized,
                $"Expected 401 Unauthorized for anonymous {method} {url}, got {(int)resp.StatusCode} ({resp.StatusCode}).");
        }

        // 3. Khởi tạo 3 tài khoản đại diện thuần cho từng vai trò: User, Editor (không kèm User), Admin
        await fixture.Factory.SeedUserAsync("role.user@renmei.vn", StrongPassword, "Asia/Ho_Chi_Minh", roleIds: [RoleIds.User]);
        await fixture.Factory.SeedUserAsync("role.editor@renmei.vn", StrongPassword, "Asia/Ho_Chi_Minh", roleIds: [RoleIds.Editor]);
        await fixture.Factory.SeedUserAsync("role.admin@renmei.vn", StrongPassword, "Asia/Ho_Chi_Minh", roleIds: [RoleIds.Admin]);

        var userAuth = await fixture.Factory.LoginAsync(client, "role.user@renmei.vn", StrongPassword);
        var editorAuth = await fixture.Factory.LoginAsync(client, "role.editor@renmei.vn", StrongPassword);
        var adminAuth = await fixture.Factory.LoginAsync(client, "role.admin@renmei.vn", StrongPassword);

        Assert.Equal([RoleNames.User], userAuth.User.Roles);
        Assert.Equal([RoleNames.Editor], editorAuth.User.Roles);
        Assert.Equal([RoleNames.Admin], adminAuth.User.Roles);

        // Cả 3 vai trò User, Editor, Admin đều được phép truy cập toàn bộ nhóm endpoint [Authorize] chung & học tập
        foreach (var (roleLabel, session) in new[]
                 {
                     (RoleNames.User, userAuth),
                     (RoleNames.Editor, editorAuth),
                     (RoleNames.Admin, adminAuth)
                 })
        {
            using (var meGet = await client.SendAsync(RenmeiWebApplicationFactory.WithBearer(
                       HttpMethod.Get, "/api/v1/me", session.AccessToken)))
            {
                Assert.Equal(HttpStatusCode.OK, meGet.StatusCode);
            }

            using (var mePatch = await client.SendAsync(RenmeiWebApplicationFactory.WithBearer(
                       HttpMethod.Patch,
                       "/api/v1/me",
                       session.AccessToken,
                       JsonContent.Create(new UpdateProfileRequest(DisplayName: $"Hồ sơ {roleLabel}", DailyNewCardGoal: 5)))))
            {
                Assert.Equal(HttpStatusCode.OK, mePatch.StatusCode);
            }

            using (var kanjiList = await client.SendAsync(RenmeiWebApplicationFactory.WithBearer(
                       HttpMethod.Get, "/api/v1/kanji?level=5", session.AccessToken)))
            {
                Assert.Equal(HttpStatusCode.OK, kanjiList.StatusCode);
            }

            using (var kanjiDetail = await client.SendAsync(RenmeiWebApplicationFactory.WithBearer(
                       HttpMethod.Get, $"/api/v1/kanji/{kanjiIds[0]}", session.AccessToken)))
            {
                Assert.Equal(HttpStatusCode.OK, kanjiDetail.StatusCode);
            }

            Guid attemptId;
            using (var startPlacement = await client.SendAsync(RenmeiWebApplicationFactory.WithBearer(
                       HttpMethod.Post, "/api/v1/placement-test/attempts", session.AccessToken)))
            {
                Assert.Equal(HttpStatusCode.Created, startPlacement.StatusCode);
                var attemptDto = await startPlacement.Content.ReadFromJsonAsync<PlacementAttemptDto>(RenmeiWebApplicationFactory.JsonOptions);
                attemptId = attemptDto!.AttemptId;
            }

            using (var submitPlacement = await client.SendAsync(RenmeiWebApplicationFactory.WithBearer(
                       HttpMethod.Post,
                       $"/api/v1/placement-test/attempts/{attemptId}/submit",
                       session.AccessToken,
                       JsonContent.Create(new PlacementSubmitRequest([])))))
            {
                Assert.Equal(HttpStatusCode.OK, submitPlacement.StatusCode);
            }

            using (var skipPlacement = await client.SendAsync(RenmeiWebApplicationFactory.WithBearer(
                       HttpMethod.Post, "/api/v1/placement-test/skip", session.AccessToken)))
            {
                Assert.Equal(HttpStatusCode.OK, skipPlacement.StatusCode);
            }

            using (var chooseLevel = await client.SendAsync(RenmeiWebApplicationFactory.WithBearer(
                       HttpMethod.Put,
                       "/api/v1/me/level",
                       session.AccessToken,
                       JsonContent.Create(new ChooseLevelRequest(5)))))
            {
                Assert.Equal(HttpStatusCode.OK, chooseLevel.StatusCode);
            }

            using (var queueToday = await client.SendAsync(RenmeiWebApplicationFactory.WithBearer(
                       HttpMethod.Get, "/api/v1/queue/today", session.AccessToken)))
            {
                Assert.Equal(HttpStatusCode.OK, queueToday.StatusCode);
            }

            using (var startLearning = await client.SendAsync(RenmeiWebApplicationFactory.WithBearer(
                       HttpMethod.Post,
                       "/api/v1/learning/start",
                       session.AccessToken,
                       JsonContent.Create(new StartLearningRequest([kanjiIds[0]])))))
            {
                Assert.Equal(HttpStatusCode.OK, startLearning.StatusCode);
            }

            using (var singleReview = await client.SendAsync(RenmeiWebApplicationFactory.WithBearer(
                       HttpMethod.Post,
                       "/api/v1/reviews",
                       session.AccessToken,
                       JsonContent.Create(new ReviewRequest(Guid.NewGuid(), kanjiIds[0], 4, TimeTakenMs: 1200)))))
            {
                Assert.Equal(HttpStatusCode.OK, singleReview.StatusCode);
            }

            using (var batchReview = await client.SendAsync(RenmeiWebApplicationFactory.WithBearer(
                       HttpMethod.Post,
                       "/api/v1/reviews/batch",
                       session.AccessToken,
                       JsonContent.Create(new ReviewBatchRequest(
                       [
                           new ReviewRequest(Guid.NewGuid(), kanjiIds[1], 5, TimeTakenMs: 950)
                       ])))))
            {
                Assert.Equal(HttpStatusCode.OK, batchReview.StatusCode);
            }

            using (var statsResp = await client.SendAsync(RenmeiWebApplicationFactory.WithBearer(
                       HttpMethod.Get, "/api/v1/stats/summary", session.AccessToken)))
            {
                Assert.Equal(HttpStatusCode.OK, statsResp.StatusCode);
            }

            using (var streakResp = await client.SendAsync(RenmeiWebApplicationFactory.WithBearer(
                       HttpMethod.Get, "/api/v1/streak", session.AccessToken)))
            {
                Assert.Equal(HttpStatusCode.OK, streakResp.StatusCode);
            }
        }

        // 4. Cô lập tài nguyên cá nhân: kể cả Editor hay Admin cũng bị chặn 403 placement-attempt-forbidden khi nộp bài Placement của User khác
        Guid userOwnedAttemptId;
        using (var userStartAttempt = await client.SendAsync(RenmeiWebApplicationFactory.WithBearer(
                   HttpMethod.Post, "/api/v1/placement-test/attempts", userAuth.AccessToken)))
        {
            Assert.Equal(HttpStatusCode.Created, userStartAttempt.StatusCode);
            userOwnedAttemptId = (await userStartAttempt.Content.ReadFromJsonAsync<PlacementAttemptDto>(RenmeiWebApplicationFactory.JsonOptions))!.AttemptId;
        }

        foreach (var privilegedToken in new[] { editorAuth.AccessToken, adminAuth.AccessToken })
        {
            using var crossSubmit = await client.SendAsync(RenmeiWebApplicationFactory.WithBearer(
                HttpMethod.Post,
                $"/api/v1/placement-test/attempts/{userOwnedAttemptId}/submit",
                privilegedToken,
                JsonContent.Create(new PlacementSubmitRequest([]))));

            Assert.Equal(HttpStatusCode.Forbidden, crossSubmit.StatusCode);
            var problem = await crossSubmit.Content.ReadFromJsonAsync<ProblemDetails>(RenmeiWebApplicationFactory.JsonOptions);
            Assert.Equal("placement-attempt-forbidden", problem!.Type);
        }

        // 5. Phân biệt hành vi DELETE /api/v1/me và POST /api/v1/auth/logout giữa User/Editor so với Admin (FR-011 AC-03)
        foreach (var session in new[] { userAuth, editorAuth, adminAuth })
        {
            using var logoutResp = await client.SendAsync(RenmeiWebApplicationFactory.WithBearer(
                HttpMethod.Post,
                "/api/v1/auth/logout",
                session.AccessToken,
                JsonContent.Create(new RefreshRequest(session.RefreshToken))));
            Assert.Equal(HttpStatusCode.NoContent, logoutResp.StatusCode);
        }

        // Admin tự gọi DELETE /api/v1/me bị chặn 409 admin-self-delete-forbidden, trong khi User & Editor tự xóa tài khoản được 202 Accepted
        using (var adminSelfDelete = await client.SendAsync(RenmeiWebApplicationFactory.WithBearer(
                   HttpMethod.Delete, "/api/v1/me", adminAuth.AccessToken)))
        {
            Assert.Equal(HttpStatusCode.Conflict, adminSelfDelete.StatusCode);
            var problem = await adminSelfDelete.Content.ReadFromJsonAsync<ProblemDetails>(RenmeiWebApplicationFactory.JsonOptions);
            Assert.Equal("admin-self-delete-forbidden", problem!.Type);
        }

        foreach (var disposableToken in new[] { userAuth.AccessToken, editorAuth.AccessToken })
        {
            using var selfDeleteResp = await client.SendAsync(RenmeiWebApplicationFactory.WithBearer(
                HttpMethod.Delete, "/api/v1/me", disposableToken));
            Assert.Equal(HttpStatusCode.Accepted, selfDeleteResp.StatusCode);
        }
    }

    [Fact]
    [Trait("Category", "SqlServerIntegration")]
    [Trait("Requirement", "FR-005")]
    [Trait("Requirement", "FR-010")]
    [Trait("Requirement", "FR-013")]
    [Trait("Requirement", "NFR-002")]
    public async Task EditorOrAdmin_kanji_endpoint_group_rejects_Anonymous_401_and_User_403_while_allowing_Editor_and_Admin_across_all_lifecycle_endpoints()
    {
        await fixture.ResetDatabaseStateAsync(BaseClock);
        using var client = fixture.Factory.CreateClient();

        var seededKanjiIds = await fixture.Factory.SeedPublishedKanjiBatchAsync(("山", 5, "SƠN", "サン"));
        var targetKanjiId = seededKanjiIds[0];

        await fixture.Factory.SeedUserAsync("kanji.user@renmei.vn", StrongPassword, roleIds: [RoleIds.User]);
        var editorUser = await fixture.Factory.SeedUserAsync("kanji.editor@renmei.vn", StrongPassword, roleIds: [RoleIds.Editor]);
        var adminUser = await fixture.Factory.SeedUserAsync("kanji.admin@renmei.vn", StrongPassword, roleIds: [RoleIds.Admin]);

        var userAuth = await fixture.Factory.LoginAsync(client, "kanji.user@renmei.vn", StrongPassword);
        var editorAuth = await fixture.Factory.LoginAsync(client, "kanji.editor@renmei.vn", StrongPassword);
        var adminAuth = await fixture.Factory.LoginAsync(client, "kanji.admin@renmei.vn", StrongPassword);

        var samplePayload = BuildCompleteKanjiPayload("川", "XUYÊN", "セン");
        const string dummyEtag = "\"AAAAAAAAB9E=\"";

        // Toàn bộ 9 endpoint trong nhóm /api/v1/admin/kanji (Policy: EditorOrAdmin)
        var kanjiGroupRequests = new (HttpMethod Method, string Url, Func<HttpContent?> BodyFactory, string? IfMatch)[]
        {
            (HttpMethod.Get, "/api/v1/admin/kanji", () => null, null),
            (HttpMethod.Get, $"/api/v1/admin/kanji/{targetKanjiId}", () => null, null),
            (HttpMethod.Get, $"/api/v1/admin/kanji/{targetKanjiId}/revisions", () => null, null),
            (HttpMethod.Post, "/api/v1/admin/kanji", () => JsonContent.Create(samplePayload), null),
            (HttpMethod.Put, $"/api/v1/admin/kanji/{targetKanjiId}", () => JsonContent.Create(samplePayload), dummyEtag),
            (HttpMethod.Post, $"/api/v1/admin/kanji/{targetKanjiId}/submit-review", () => null, dummyEtag),
            (HttpMethod.Post, $"/api/v1/admin/kanji/{targetKanjiId}/return-draft", () => JsonContent.Create(new ReturnDraftKanjiRequest("Thiếu ví dụ")), dummyEtag),
            (HttpMethod.Post, $"/api/v1/admin/kanji/{targetKanjiId}/publish", () => null, dummyEtag),
            (HttpMethod.Post, $"/api/v1/admin/kanji/{targetKanjiId}/archive", () => null, dummyEtag)
        };

        // 1. Anonymous -> 401 Unauthorized trên cả 9 endpoint
        foreach (var (method, url, bodyFactory, ifMatch) in kanjiGroupRequests)
        {
            using var req = new HttpRequestMessage(method, url) { Content = bodyFactory() };
            if (ifMatch is not null)
            {
                req.Headers.TryAddWithoutValidation("If-Match", ifMatch);
            }

            using var resp = await client.SendAsync(req);
            Assert.Equal(HttpStatusCode.Unauthorized, resp.StatusCode);
        }

        // 2. User thường -> 403 Forbidden trên cả 9 endpoint (chặn ngay ở middleware Authorization trước khi vào Controller/DB)
        foreach (var (method, url, bodyFactory, ifMatch) in kanjiGroupRequests)
        {
            using var req = RenmeiWebApplicationFactory.WithBearer(method, url, userAuth.AccessToken, bodyFactory(), ifMatch);
            using var resp = await client.SendAsync(req);
            Assert.True(
                resp.StatusCode == HttpStatusCode.Forbidden,
                $"Expected 403 Forbidden for User calling {method} {url}, got {(int)resp.StatusCode}.");
        }

        using (var dbVerifyScope = fixture.Factory.Services.CreateScope())
        {
            var db = dbVerifyScope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            Assert.Equal(1, await db.Kanji.CountAsync());
            Assert.Equal(0, await db.AuditLogs.CountAsync());
        }

        // 3. Editor và Admin đều thực thi thành công trọn vẹn cả 9 endpoint vòng đời Kanji với SQL Server rowversion ETag thật
        await ExerciseFullAdminKanjiLifecycleAsync(
            client,
            editorAuth.AccessToken,
            character: "川",
            hanViet: "XUYÊN",
            kana: "セン");

        await ExerciseFullAdminKanjiLifecycleAsync(
            client,
            adminAuth.AccessToken,
            character: "火",
            hanViet: "HỎA",
            kana: "カ");

        using (var auditScope = fixture.Factory.Services.CreateScope())
        {
            var db = auditScope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var actorIds = await db.AuditLogs
                .AsNoTracking()
                .Where(a => a.EntityType == "Kanji")
                .Select(a => a.ActorUserId)
                .Distinct()
                .ToListAsync();

            Assert.Contains(editorUser.Id, actorIds);
            Assert.Contains(adminUser.Id, actorIds);
        }
    }

    [Fact]
    [Trait("Category", "SqlServerIntegration")]
    [Trait("Requirement", "FR-011")]
    [Trait("Requirement", "FR-013")]
    [Trait("Requirement", "NFR-002")]
    [Trait("Requirement", "NFR-004")]
    public async Task AdminOnly_users_and_audit_logs_endpoint_groups_reject_Anonymous_401_and_User_or_Editor_403_while_allowing_Admin()
    {
        await fixture.ResetDatabaseStateAsync(BaseClock);
        using var client = fixture.Factory.CreateClient();

        var normalUser = await fixture.Factory.SeedUserAsync("rbac.user@renmei.vn", StrongPassword, roleIds: [RoleIds.User]);
        var editorUser = await fixture.Factory.SeedUserAsync("rbac.editor@renmei.vn", StrongPassword, roleIds: [RoleIds.User, RoleIds.Editor]);
        var adminUser = await fixture.Factory.SeedUserAsync("rbac.admin@renmei.vn", StrongPassword, roleIds: [RoleIds.Admin]);
        var targetUser = await fixture.Factory.SeedUserAsync("rbac.target@renmei.vn", StrongPassword, roleIds: [RoleIds.User]);

        var userAuth = await fixture.Factory.LoginAsync(client, normalUser.Email, StrongPassword);
        var editorAuth = await fixture.Factory.LoginAsync(client, editorUser.Email, StrongPassword);
        var adminAuth = await fixture.Factory.LoginAsync(client, adminUser.Email, StrongPassword);
        var targetAuth = await fixture.Factory.LoginAsync(client, targetUser.Email, StrongPassword);

        // Toàn bộ 5 endpoint thuộc nhóm AdminOnly (/api/v1/admin/users & /api/v1/admin/audit-logs)
        var adminOnlyRequests = new (HttpMethod Method, string Url, Func<HttpContent?> BodyFactory)[]
        {
            (HttpMethod.Get, "/api/v1/admin/users", () => null),
            (HttpMethod.Put, $"/api/v1/admin/users/{targetUser.Id}/roles", () => JsonContent.Create(new UpdateUserRolesRequest([RoleIds.User, RoleIds.Editor]))),
            (HttpMethod.Patch, $"/api/v1/admin/users/{targetUser.Id}/status", () => JsonContent.Create(new UpdateUserStatusRequest(UserStatus.Locked))),
            (HttpMethod.Delete, $"/api/v1/admin/users/{targetUser.Id}", () => null),
            (HttpMethod.Get, "/api/v1/admin/audit-logs", () => null)
        };

        // 1. Anonymous -> 401 Unauthorized trên cả 5 endpoint AdminOnly
        foreach (var (method, url, bodyFactory) in adminOnlyRequests)
        {
            using var req = new HttpRequestMessage(method, url) { Content = bodyFactory() };
            using var resp = await client.SendAsync(req);
            Assert.Equal(HttpStatusCode.Unauthorized, resp.StatusCode);
        }

        // 2. Cả User lẫn Editor đều bị chặn 403 Forbidden trên toàn bộ 5 endpoint AdminOnly (kể cả khi cố tự nâng quyền thành Admin)
        foreach (var (roleName, actorId, accessToken) in new[]
                 {
                     (RoleNames.User, normalUser.Id, userAuth.AccessToken),
                     (RoleNames.Editor, editorUser.Id, editorAuth.AccessToken)
                 })
        {
            foreach (var (method, url, bodyFactory) in adminOnlyRequests)
            {
                using var req = RenmeiWebApplicationFactory.WithBearer(method, url, accessToken, bodyFactory());
                using var resp = await client.SendAsync(req);
                Assert.True(
                    resp.StatusCode == HttpStatusCode.Forbidden,
                    $"Expected 403 Forbidden for {roleName} calling {method} {url}, got {(int)resp.StatusCode}.");
            }

            // Thử tự leo thang đặc quyền PUT /api/v1/admin/users/{self}/roles -> bắt buộc bị chặn 403 Forbidden
            using var selfEscalationResp = await client.SendAsync(RenmeiWebApplicationFactory.WithBearer(
                HttpMethod.Put,
                $"/api/v1/admin/users/{actorId}/roles",
                accessToken,
                JsonContent.Create(new UpdateUserRolesRequest([RoleIds.Admin]))));
            Assert.Equal(HttpStatusCode.Forbidden, selfEscalationResp.StatusCode);
        }

        // Xác minh DB SQL Server hoàn toàn không bị thay đổi bởi các lời gọi trái phép của User và Editor
        using (var checkScope = fixture.Factory.Services.CreateScope())
        {
            var db = checkScope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var targetInDb = await db.Users.AsNoTracking().Include(u => u.Roles).SingleAsync(u => u.Id == targetUser.Id);
            Assert.Equal(UserStatus.Active, targetInDb.Status);
            Assert.Equal([RoleIds.User], targetInDb.Roles.Select(r => r.RoleId));

            var editorInDb = await db.Users.AsNoTracking().Include(u => u.Roles).SingleAsync(u => u.Id == editorUser.Id);
            Assert.DoesNotContain(editorInDb.Roles, r => r.RoleId == RoleIds.Admin);
            Assert.Equal(0, await db.AuditLogs.CountAsync());
        }

        // 3. Admin gọi thành công toàn bộ 5 endpoint AdminOnly trên targetUser
        using (var listUsersResp = await client.SendAsync(RenmeiWebApplicationFactory.WithBearer(
                   HttpMethod.Get, "/api/v1/admin/users?page=1&pageSize=10", adminAuth.AccessToken)))
        {
            Assert.Equal(HttpStatusCode.OK, listUsersResp.StatusCode);
            var pagedUsers = await listUsersResp.Content.ReadFromJsonAsync<PagedResult<AdminUserDto>>(RenmeiWebApplicationFactory.JsonOptions);
            Assert.Equal(4, pagedUsers!.TotalItems);
        }

        using (var updateRolesResp = await client.SendAsync(RenmeiWebApplicationFactory.WithBearer(
                   HttpMethod.Put,
                   $"/api/v1/admin/users/{targetUser.Id}/roles",
                   adminAuth.AccessToken,
                   JsonContent.Create(new UpdateUserRolesRequest([RoleIds.User, RoleIds.Editor])))))
        {
            Assert.Equal(HttpStatusCode.OK, updateRolesResp.StatusCode);
            var updatedDto = await updateRolesResp.Content.ReadFromJsonAsync<AdminUserDto>(RenmeiWebApplicationFactory.JsonOptions);
            Assert.Contains(RoleNames.Editor, updatedDto!.Roles);
        }

        using (var lockUserResp = await client.SendAsync(RenmeiWebApplicationFactory.WithBearer(
                   HttpMethod.Patch,
                   $"/api/v1/admin/users/{targetUser.Id}/status",
                   adminAuth.AccessToken,
                   JsonContent.Create(new UpdateUserStatusRequest(UserStatus.Locked)))))
        {
            Assert.Equal(HttpStatusCode.OK, lockUserResp.StatusCode);
        }

        // Refresh Token của targetUser đã bị thu hồi ngay khi Admin khóa (FR-011 AC-01)
        using (var targetRefreshAfterLock = await client.PostAsJsonAsync(
                   "/api/v1/auth/refresh",
                   new RefreshRequest(targetAuth.RefreshToken)))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, targetRefreshAfterLock.StatusCode);
        }

        using (var unlockUserResp = await client.SendAsync(RenmeiWebApplicationFactory.WithBearer(
                   HttpMethod.Patch,
                   $"/api/v1/admin/users/{targetUser.Id}/status",
                   adminAuth.AccessToken,
                   JsonContent.Create(new UpdateUserStatusRequest(UserStatus.Active)))))
        {
            Assert.Equal(HttpStatusCode.OK, unlockUserResp.StatusCode);
        }

        using (var deleteUserResp = await client.SendAsync(RenmeiWebApplicationFactory.WithBearer(
                   HttpMethod.Delete,
                   $"/api/v1/admin/users/{targetUser.Id}",
                   adminAuth.AccessToken)))
        {
            Assert.Equal(HttpStatusCode.OK, deleteUserResp.StatusCode);
            var deletedDto = await deleteUserResp.Content.ReadFromJsonAsync<AdminUserDto>(RenmeiWebApplicationFactory.JsonOptions);
            Assert.Equal(UserStatus.Deleted, deletedDto!.Status);
        }

        // Admin vẫn bị chặn 409 Conflict khi tự khóa / tự đổi quyền / tự xóa chính mình (FR-011 AC-03)
        using (var selfLock = await client.SendAsync(RenmeiWebApplicationFactory.WithBearer(
                   HttpMethod.Patch,
                   $"/api/v1/admin/users/{adminUser.Id}/status",
                   adminAuth.AccessToken,
                   JsonContent.Create(new UpdateUserStatusRequest(UserStatus.Locked)))))
        {
            Assert.Equal(HttpStatusCode.Conflict, selfLock.StatusCode);
            Assert.Equal(
                "admin-self-lock-forbidden",
                (await selfLock.Content.ReadFromJsonAsync<ProblemDetails>(RenmeiWebApplicationFactory.JsonOptions))!.Type);
        }

        using (var selfRoles = await client.SendAsync(RenmeiWebApplicationFactory.WithBearer(
                   HttpMethod.Put,
                   $"/api/v1/admin/users/{adminUser.Id}/roles",
                   adminAuth.AccessToken,
                   JsonContent.Create(new UpdateUserRolesRequest([RoleIds.Editor])))))
        {
            Assert.Equal(HttpStatusCode.Conflict, selfRoles.StatusCode);
            Assert.Equal(
                "admin-self-role-change-forbidden",
                (await selfRoles.Content.ReadFromJsonAsync<ProblemDetails>(RenmeiWebApplicationFactory.JsonOptions))!.Type);
        }

        using (var selfDelete = await client.SendAsync(RenmeiWebApplicationFactory.WithBearer(
                   HttpMethod.Delete,
                   $"/api/v1/admin/users/{adminUser.Id}",
                   adminAuth.AccessToken)))
        {
            Assert.Equal(HttpStatusCode.Conflict, selfDelete.StatusCode);
            Assert.Equal(
                "admin-self-delete-forbidden",
                (await selfDelete.Content.ReadFromJsonAsync<ProblemDetails>(RenmeiWebApplicationFactory.JsonOptions))!.Type);
        }

        // Admin truy vấn GET /api/v1/admin/audit-logs đọc đầy đủ lịch sử thao tác quản trị, và không có endpoint sửa/xóa AuditLogs (FR-013 AC-02)
        using (var auditListResp = await client.SendAsync(RenmeiWebApplicationFactory.WithBearer(
                   HttpMethod.Get,
                   $"/api/v1/admin/audit-logs?actorUserId={adminUser.Id}",
                   adminAuth.AccessToken)))
        {
            Assert.Equal(HttpStatusCode.OK, auditListResp.StatusCode);
            var auditPage = await auditListResp.Content.ReadFromJsonAsync<PagedResult<AuditLogDto>>(RenmeiWebApplicationFactory.JsonOptions);
            Assert.NotNull(auditPage);
            Assert.True(auditPage.TotalItems >= 4);
            Assert.Contains(auditPage.Items, a => a.Action == "LOCK_USER");
            Assert.Contains(auditPage.Items, a => a.Action == "UNLOCK_USER");
            Assert.Contains(auditPage.Items, a => a.Action == "DELETE_USER");
        }

        foreach (var disallowedAuditMutation in new[] { HttpMethod.Post, HttpMethod.Put, HttpMethod.Patch, HttpMethod.Delete })
        {
            using var mutateAuditResp = await client.SendAsync(RenmeiWebApplicationFactory.WithBearer(
                disallowedAuditMutation,
                "/api/v1/admin/audit-logs",
                adminAuth.AccessToken));
            Assert.Equal(HttpStatusCode.MethodNotAllowed, mutateAuditResp.StatusCode);
        }
    }

    [Fact]
    [Trait("Category", "SqlServerIntegration")]
    [Trait("Requirement", "FR-011")]
    [Trait("Requirement", "NFR-002")]
    public async Task Dynamic_role_transitions_User_to_Editor_to_Admin_and_demotion_back_to_User_take_effect_on_token_refresh_across_all_endpoint_groups()
    {
        await fixture.ResetDatabaseStateAsync(BaseClock);
        using var client = fixture.Factory.CreateClient();

        await fixture.Factory.SeedUserAsync("root.admin@renmei.vn", StrongPassword, roleIds: [RoleIds.Admin]);
        var staff = await fixture.Factory.SeedUserAsync("staff.flow@renmei.vn", StrongPassword, roleIds: [RoleIds.User]);

        var rootAdminAuth = await fixture.Factory.LoginAsync(client, "root.admin@renmei.vn", StrongPassword);
        var staffAuth = await fixture.Factory.LoginAsync(client, staff.Email, StrongPassword);

        // Giai đoạn 1: Đang là User -> nhóm Learner 200 OK, EditorOrAdmin 403, AdminOnly 403
        await AssertEndpointGroupMatrixAsync(
            client,
            staffAuth.AccessToken,
            expectedLearner: HttpStatusCode.OK,
            expectedEditorOrAdmin: HttpStatusCode.Forbidden,
            expectedAdminOnly: HttpStatusCode.Forbidden);

        // Giai đoạn 2: Root Admin nâng quyền User -> Editor (FR-011 AC-02)
        using (var grantEditorResp = await client.SendAsync(RenmeiWebApplicationFactory.WithBearer(
                   HttpMethod.Put,
                   $"/api/v1/admin/users/{staff.Id}/roles",
                   rootAdminAuth.AccessToken,
                   JsonContent.Create(new UpdateUserRolesRequest([RoleIds.User, RoleIds.Editor])))))
        {
            Assert.Equal(HttpStatusCode.OK, grantEditorResp.StatusCode);
        }

        // Trước khi Refresh Token, JWT cũ vẫn chỉ mang claim role=User -> vẫn bị chặn 403 ở /api/v1/admin/kanji
        await AssertEndpointGroupMatrixAsync(
            client,
            staffAuth.AccessToken,
            expectedLearner: HttpStatusCode.OK,
            expectedEditorOrAdmin: HttpStatusCode.Forbidden,
            expectedAdminOnly: HttpStatusCode.Forbidden);

        // Sau khi Refresh Token, JWT mới mang claim role=Editor -> vào được EditorOrAdmin (200), vẫn bị chặn AdminOnly (403)
        staffAuth = await RotateRefreshAsync(client, staffAuth.RefreshToken);
        Assert.Contains(RoleNames.Editor, staffAuth.User.Roles);
        await AssertEndpointGroupMatrixAsync(
            client,
            staffAuth.AccessToken,
            expectedLearner: HttpStatusCode.OK,
            expectedEditorOrAdmin: HttpStatusCode.OK,
            expectedAdminOnly: HttpStatusCode.Forbidden);

        // Giai đoạn 3: Root Admin nâng tiếp Editor -> Admin -> sau Refresh mở khóa toàn bộ 3 nhóm endpoint (200 OK)
        using (var grantAdminResp = await client.SendAsync(RenmeiWebApplicationFactory.WithBearer(
                   HttpMethod.Put,
                   $"/api/v1/admin/users/{staff.Id}/roles",
                   rootAdminAuth.AccessToken,
                   JsonContent.Create(new UpdateUserRolesRequest([RoleIds.User, RoleIds.Admin])))))
        {
            Assert.Equal(HttpStatusCode.OK, grantAdminResp.StatusCode);
        }

        staffAuth = await RotateRefreshAsync(client, staffAuth.RefreshToken);
        Assert.Contains(RoleNames.Admin, staffAuth.User.Roles);
        await AssertEndpointGroupMatrixAsync(
            client,
            staffAuth.AccessToken,
            expectedLearner: HttpStatusCode.OK,
            expectedEditorOrAdmin: HttpStatusCode.OK,
            expectedAdminOnly: HttpStatusCode.OK);

        // Giai đoạn 4: Root Admin hạ quyền Admin thứ hai về lại User -> sau Refresh mất ngay quyền ở cả AdminOnly lẫn EditorOrAdmin (403)
        using (var demoteToUserResp = await client.SendAsync(RenmeiWebApplicationFactory.WithBearer(
                   HttpMethod.Put,
                   $"/api/v1/admin/users/{staff.Id}/roles",
                   rootAdminAuth.AccessToken,
                   JsonContent.Create(new UpdateUserRolesRequest([RoleIds.User])))))
        {
            Assert.Equal(HttpStatusCode.OK, demoteToUserResp.StatusCode);
        }

        staffAuth = await RotateRefreshAsync(client, staffAuth.RefreshToken);
        Assert.Equal([RoleNames.User], staffAuth.User.Roles);
        await AssertEndpointGroupMatrixAsync(
            client,
            staffAuth.AccessToken,
            expectedLearner: HttpStatusCode.OK,
            expectedEditorOrAdmin: HttpStatusCode.Forbidden,
            expectedAdminOnly: HttpStatusCode.Forbidden);
    }

    [Fact]
    [Trait("Category", "SqlServerIntegration")]
    [Trait("Requirement", "FR-001")]
    [Trait("Requirement", "FR-011")]
    [Trait("Requirement", "NFR-002")]
    public async Task Tampered_or_unrecognized_role_tokens_and_locked_accounts_with_unexpired_tokens_are_blocked_appropriately()
    {
        await fixture.ResetDatabaseStateAsync(BaseClock);
        using var client = fixture.Factory.CreateClient();

        var kanjiIds = await fixture.Factory.SeedPublishedKanjiBatchAsync(("木", 5, "MỘC", "モク"));
        var learner = await fixture.Factory.SeedUserAsync("tamper.user@renmei.vn", StrongPassword, roleIds: [RoleIds.User]);
        await fixture.Factory.SeedUserAsync("guard.admin@renmei.vn", StrongPassword, roleIds: [RoleIds.Admin]);

        var learnerAuth = await fixture.Factory.LoginAsync(client, learner.Email, StrongPassword);
        var adminAuth = await fixture.Factory.LoginAsync(client, "guard.admin@renmei.vn", StrongPassword);
        var nowUtc = fixture.Factory.Clock.GetUtcNow().UtcDateTime;

        // 1. JWT giả mạo chữ ký (ký bằng khóa bí mật khác) dù gắn claim role=Admin -> 401 Unauthorized ở mọi nhóm endpoint
        var wrongKey = new SymmetricSecurityKey(RandomNumberGenerator.GetBytes(48));
        var forgedAdminToken = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = RenmeiWebApplicationFactory.TestJwtIssuer,
            Audience = RenmeiWebApplicationFactory.TestJwtAudience,
            Subject = new ClaimsIdentity(
            [
                new Claim("sub", learner.Id.ToString()),
                new Claim("jti", Guid.NewGuid().ToString()),
                new Claim("role", RoleNames.Admin)
            ]),
            IssuedAt = nowUtc,
            NotBefore = nowUtc,
            Expires = nowUtc.AddMinutes(15),
            SigningCredentials = new SigningCredentials(wrongKey, SecurityAlgorithms.HmacSha256)
        });

        // 2. JWT không chữ ký (alg: none) tự gắn claim role=Admin -> 401 Unauthorized ở mọi nhóm endpoint
        static string Base64Url(string raw)
            => Convert.ToBase64String(Encoding.UTF8.GetBytes(raw))
                .TrimEnd('=')
                .Replace('+', '-')
                .Replace('/', '_');

        var algNoneAdminToken =
            $"{Base64Url("{\"alg\":\"none\",\"typ\":\"JWT\"}")}." +
            $"{Base64Url($"{{\"sub\":\"{learner.Id}\",\"iss\":\"{RenmeiWebApplicationFactory.TestJwtIssuer}\",\"aud\":\"{RenmeiWebApplicationFactory.TestJwtAudience}\",\"role\":\"Admin\"}}")}.";

        foreach (var forgedToken in new[] { forgedAdminToken, algNoneAdminToken })
        {
            foreach (var probeUrl in new[]
                     {
                         "/api/v1/me",
                         "/api/v1/kanji",
                         "/api/v1/admin/kanji",
                         "/api/v1/admin/users",
                         "/api/v1/admin/audit-logs"
                     })
            {
                using var resp = await client.SendAsync(RenmeiWebApplicationFactory.WithBearer(
                    HttpMethod.Get, probeUrl, forgedToken));
                Assert.Equal(HttpStatusCode.Unauthorized, resp.StatusCode);
            }
        }

        // 3. JWT đúng chữ ký nhưng mang claim role lạ không thuộc hệ thống ("Moderator") -> vào được [Authorize] chung, bị chặn 403 ở EditorOrAdmin & AdminOnly
        var unknownRoleToken = fixture.Factory.CreateCustomAccessToken(
            learner.Id,
            nowUtc,
            nowUtc.AddMinutes(15),
            "Moderator");

        await AssertEndpointGroupMatrixAsync(
            client,
            unknownRoleToken,
            expectedLearner: HttpStatusCode.OK,
            expectedEditorOrAdmin: HttpStatusCode.Forbidden,
            expectedAdminOnly: HttpStatusCode.Forbidden);

        // 4. Khi tài khoản bị Admin khóa (Locked), dù Access Token 15 phút cũ chưa hết hạn vẫn bị từ chối 401 ngay tại các endpoint kiểm tra trạng thái tài khoản Active
        using (var lockResp = await client.SendAsync(RenmeiWebApplicationFactory.WithBearer(
                   HttpMethod.Patch,
                   $"/api/v1/admin/users/{learner.Id}/status",
                   adminAuth.AccessToken,
                   JsonContent.Create(new UpdateUserStatusRequest(UserStatus.Locked)))))
        {
            Assert.Equal(HttpStatusCode.OK, lockResp.StatusCode);
        }

        var lockedAccountProbes = new (HttpMethod Method, string Url, HttpContent? Body)[]
        {
            (HttpMethod.Get, "/api/v1/me", null),
            (HttpMethod.Patch, "/api/v1/me", JsonContent.Create(new UpdateProfileRequest(DisplayName: "Locked"))),
            (HttpMethod.Put, "/api/v1/me/level", JsonContent.Create(new ChooseLevelRequest(5))),
            (HttpMethod.Delete, "/api/v1/me", null),
            (HttpMethod.Get, "/api/v1/queue/today", null),
            (HttpMethod.Post, "/api/v1/learning/start", JsonContent.Create(new StartLearningRequest([kanjiIds[0]]))),
            (HttpMethod.Post, "/api/v1/reviews", JsonContent.Create(new ReviewRequest(Guid.NewGuid(), kanjiIds[0], 4))),
            (HttpMethod.Post, "/api/v1/placement-test/attempts", null),
            (HttpMethod.Get, "/api/v1/stats/summary", null),
            (HttpMethod.Get, "/api/v1/streak", null)
        };

        foreach (var (method, url, body) in lockedAccountProbes)
        {
            using var resp = await client.SendAsync(RenmeiWebApplicationFactory.WithBearer(
                method, url, learnerAuth.AccessToken, body));
            Assert.True(
                resp.StatusCode == HttpStatusCode.Unauthorized,
                $"Expected 401 Unauthorized for locked account calling {method} {url} with unexpired JWT, got {(int)resp.StatusCode}.");
        }
    }

    private static SaveKanjiRequest BuildCompleteKanjiPayload(string character, string hanViet, string kana)
    {
        var codePointHex = $"{(int)character[0]:x4}";
        return new SaveKanjiRequest(
            Character: character,
            JlptLevel: 5,
            StrokeCount: 3,
            Radical: character,
            MnemonicVi: $"Gợi nhớ chữ {hanViet}",
            MnemonicImageUrl: $"https://cdn.renmei.app/media/n5/image/{codePointHex}.webp",
            StrokeOrderAnimationUrl: $"https://cdn.renmei.app/media/n5/stroke/{codePointHex}.gif",
            AudioUrl: $"https://cdn.renmei.app/media/n5/audio/{codePointHex}.mp3",
            SourceId: null,
            Readings: [new SaveReadingRequest(ReadingType.On, kana, "romaji")],
            Meanings:
            [
                new SaveMeaningRequest("vi", MeaningType.HanViet, hanViet, 0),
                new SaveMeaningRequest("vi", MeaningType.Meaning, $"Nghĩa của {hanViet}", 1)
            ],
            ExampleWords:
            [
                new SaveExampleWordRequest($"{character}口", kana, $"Ví dụ {hanViet}", $"{character}を見ます。")
            ]);
    }

    private static async Task ExerciseFullAdminKanjiLifecycleAsync(
        HttpClient client,
        string accessToken,
        string character,
        string hanViet,
        string kana)
    {
        var payload = BuildCompleteKanjiPayload(character, hanViet, kana);

        // 1. POST /api/v1/admin/kanji (Create Draft)
        int kanjiId;
        string etag;
        using (var createResp = await client.SendAsync(RenmeiWebApplicationFactory.WithBearer(
                   HttpMethod.Post,
                   "/api/v1/admin/kanji",
                   accessToken,
                   JsonContent.Create(payload))))
        {
            Assert.Equal(HttpStatusCode.Created, createResp.StatusCode);
            etag = createResp.Headers.ETag!.Tag;
            var created = await createResp.Content.ReadFromJsonAsync<KanjiAdminDetailDto>(RenmeiWebApplicationFactory.JsonOptions);
            kanjiId = created!.Id;
            Assert.Equal(KanjiStatus.Draft, created.Status);
        }

        // 2. GET /api/v1/admin/kanji/{id}
        using (var getDetailResp = await client.SendAsync(RenmeiWebApplicationFactory.WithBearer(
                   HttpMethod.Get,
                   $"/api/v1/admin/kanji/{kanjiId}",
                   accessToken)))
        {
            Assert.Equal(HttpStatusCode.OK, getDetailResp.StatusCode);
            etag = getDetailResp.Headers.ETag!.Tag;
        }

        // 3. PUT /api/v1/admin/kanji/{id} (Update Draft kèm If-Match từ cột rowversion của SQL Server)
        var updatedPayload = payload with { MnemonicVi = $"Đã biên tập: {hanViet}" };
        using (var putResp = await client.SendAsync(RenmeiWebApplicationFactory.WithBearer(
                   HttpMethod.Put,
                   $"/api/v1/admin/kanji/{kanjiId}",
                   accessToken,
                   JsonContent.Create(updatedPayload),
                   ifMatch: etag)))
        {
            Assert.Equal(HttpStatusCode.OK, putResp.StatusCode);
            etag = putResp.Headers.ETag!.Tag;
        }

        // 4. POST /api/v1/admin/kanji/{id}/submit-review (Draft -> InReview)
        using (var submitResp = await client.SendAsync(RenmeiWebApplicationFactory.WithBearer(
                   HttpMethod.Post,
                   $"/api/v1/admin/kanji/{kanjiId}/submit-review",
                   accessToken,
                   ifMatch: etag)))
        {
            Assert.Equal(HttpStatusCode.OK, submitResp.StatusCode);
            etag = submitResp.Headers.ETag!.Tag;
        }

        // 5. POST /api/v1/admin/kanji/{id}/return-draft (InReview -> Draft)
        using (var returnDraftResp = await client.SendAsync(RenmeiWebApplicationFactory.WithBearer(
                   HttpMethod.Post,
                   $"/api/v1/admin/kanji/{kanjiId}/return-draft",
                   accessToken,
                   JsonContent.Create(new ReturnDraftKanjiRequest("Rà soát lại câu ví dụ")),
                   ifMatch: etag)))
        {
            Assert.Equal(HttpStatusCode.OK, returnDraftResp.StatusCode);
            etag = returnDraftResp.Headers.ETag!.Tag;
        }

        // Gửi duyệt lại để chuyển sang Published
        using (var resubmitResp = await client.SendAsync(RenmeiWebApplicationFactory.WithBearer(
                   HttpMethod.Post,
                   $"/api/v1/admin/kanji/{kanjiId}/submit-review",
                   accessToken,
                   ifMatch: etag)))
        {
            Assert.Equal(HttpStatusCode.OK, resubmitResp.StatusCode);
            etag = resubmitResp.Headers.ETag!.Tag;
        }

        // 6. POST /api/v1/admin/kanji/{id}/publish (InReview -> Published)
        using (var publishResp = await client.SendAsync(RenmeiWebApplicationFactory.WithBearer(
                   HttpMethod.Post,
                   $"/api/v1/admin/kanji/{kanjiId}/publish",
                   accessToken,
                   ifMatch: etag)))
        {
            Assert.Equal(HttpStatusCode.OK, publishResp.StatusCode);
            etag = publishResp.Headers.ETag!.Tag;
        }

        // Cập nhật Kanji đang Published để sinh snapshot KanjiRevision trên SQL Server
        using (var updatePublishedResp = await client.SendAsync(RenmeiWebApplicationFactory.WithBearer(
                   HttpMethod.Put,
                   $"/api/v1/admin/kanji/{kanjiId}",
                   accessToken,
                   JsonContent.Create(updatedPayload with { MnemonicVi = $"Bản xuất bản v2: {hanViet}" }),
                   ifMatch: etag)))
        {
            Assert.Equal(HttpStatusCode.OK, updatePublishedResp.StatusCode);
            etag = updatePublishedResp.Headers.ETag!.Tag;
        }

        // 7. GET /api/v1/admin/kanji/{id}/revisions
        using (var revisionsResp = await client.SendAsync(RenmeiWebApplicationFactory.WithBearer(
                   HttpMethod.Get,
                   $"/api/v1/admin/kanji/{kanjiId}/revisions",
                   accessToken)))
        {
            Assert.Equal(HttpStatusCode.OK, revisionsResp.StatusCode);
            var revisions = await revisionsResp.Content.ReadFromJsonAsync<IReadOnlyList<KanjiRevisionDto>>(RenmeiWebApplicationFactory.JsonOptions);
            Assert.NotEmpty(revisions!);
        }

        // 8. POST /api/v1/admin/kanji/{id}/archive (Published -> Archived)
        using (var archiveResp = await client.SendAsync(RenmeiWebApplicationFactory.WithBearer(
                   HttpMethod.Post,
                   $"/api/v1/admin/kanji/{kanjiId}/archive",
                   accessToken,
                   ifMatch: etag)))
        {
            Assert.Equal(HttpStatusCode.OK, archiveResp.StatusCode);
        }

        // 9. GET /api/v1/admin/kanji
        using (var listResp = await client.SendAsync(RenmeiWebApplicationFactory.WithBearer(
                   HttpMethod.Get,
                   $"/api/v1/admin/kanji?q={Uri.EscapeDataString(character)}",
                   accessToken)))
        {
            Assert.Equal(HttpStatusCode.OK, listResp.StatusCode);
            var listPage = await listResp.Content.ReadFromJsonAsync<PagedResult<AdminKanjiSummaryDto>>(RenmeiWebApplicationFactory.JsonOptions);
            Assert.Contains(listPage!.Items, i => i.Id == kanjiId && i.Status == KanjiStatus.Archived);
        }
    }

    private static async Task<AuthResponseDto> RotateRefreshAsync(HttpClient client, string refreshToken)
    {
        using var resp = await client.PostAsJsonAsync("/api/v1/auth/refresh", new RefreshRequest(refreshToken));
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        return (await resp.Content.ReadFromJsonAsync<AuthResponseDto>(RenmeiWebApplicationFactory.JsonOptions))!;
    }

    private static async Task AssertEndpointGroupMatrixAsync(
        HttpClient client,
        string accessToken,
        HttpStatusCode expectedLearner,
        HttpStatusCode expectedEditorOrAdmin,
        HttpStatusCode expectedAdminOnly)
    {
        foreach (var learnerUrl in new[] { "/api/v1/me", "/api/v1/kanji", "/api/v1/queue/today", "/api/v1/stats/summary", "/api/v1/streak" })
        {
            using var resp = await client.SendAsync(RenmeiWebApplicationFactory.WithBearer(
                HttpMethod.Get, learnerUrl, accessToken));
            Assert.Equal(expectedLearner, resp.StatusCode);
        }

        using (var editorResp = await client.SendAsync(RenmeiWebApplicationFactory.WithBearer(
                   HttpMethod.Get, "/api/v1/admin/kanji", accessToken)))
        {
            Assert.Equal(expectedEditorOrAdmin, editorResp.StatusCode);
        }

        foreach (var adminOnlyUrl in new[] { "/api/v1/admin/users", "/api/v1/admin/audit-logs" })
        {
            using var adminResp = await client.SendAsync(RenmeiWebApplicationFactory.WithBearer(
                HttpMethod.Get, adminOnlyUrl, accessToken));
            Assert.Equal(expectedAdminOnly, adminResp.StatusCode);
        }
    }
}
