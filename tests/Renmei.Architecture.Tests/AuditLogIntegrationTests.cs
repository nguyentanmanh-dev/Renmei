using System.Net;
using System.Net.Http.Json;
using Renmei.Application.Common;
using Renmei.Application.Features.Auditing;
using Renmei.Application.Features.KanjiAdmin;
using Renmei.Application.Features.UserAdmin;
using Renmei.Architecture.Tests.Support;
using Renmei.Domain.Enums;
using Renmei.Domain.Users;

namespace Renmei.Architecture.Tests;

public sealed class AuditLogIntegrationTests
{
    [Fact]
    [Trait("Requirement", "FR-013")]
    [Trait("Requirement", "NFR-002")]
    [Trait("Requirement", "NFR-004")]
    public async Task All_admin_write_endpoints_record_AuditLogs_and_GET_audit_logs_enforces_AdminOnly_filtering_and_immutability()
    {
        await using var host = await TestWebApiHost.StartAsync();
        const string password = "StrongPassword#2026";

        var admin = await host.SeedUserAsync("admin@renmei.vn", password, RoleIds.Admin);
        var editor = await host.SeedUserAsync("editor@renmei.vn", password, RoleIds.User, RoleIds.Editor);
        var learner = await host.SeedUserAsync("learner@renmei.vn", password, RoleIds.User);

        var adminAuth = await host.LoginAsync("admin@renmei.vn", password);
        var editorAuth = await host.LoginAsync("editor@renmei.vn", password);
        var learnerAuth = await host.LoginAsync("learner@renmei.vn", password);

        // 1. Editor thực hiện đủ 5 thao tác ghi trên AdminKanjiController
        var saveKanji = new SaveKanjiRequest(
            Character: "日",
            JlptLevel: 5,
            StrokeCount: 4,
            Radical: "日",
            MnemonicVi: "Hình mặt trời",
            MnemonicImageUrl: "/media/n5/image/65e5.webp",
            StrokeOrderAnimationUrl: "/media/n5/stroke/65e5.gif",
            AudioUrl: "/media/n5/audio/65e5-1.mp3",
            SourceId: null,
            Readings: [new SaveReadingRequest(ReadingType.On, "ニチ", "nichi")],
            Meanings: [new SaveMeaningRequest("vi", MeaningType.HanViet, "nhật", 0)],
            ExampleWords: [new SaveExampleWordRequest("日本", "にほん", "Nhật Bản", "日本へ行きます。")]);

        var createResp = await host.Client.SendAsync(TestWebApiHost.WithBearer(
            HttpMethod.Post,
            "/api/v1/admin/kanji",
            editorAuth.AccessToken,
            JsonContent.Create(saveKanji)));
        Assert.Equal(HttpStatusCode.Created, createResp.StatusCode);
        var etag1 = createResp.Headers.ETag!.Tag;
        var createdKanji = (await createResp.Content.ReadFromJsonAsync<KanjiAdminDetailDto>(TestWebApiHost.JsonOptions))!;

        var updateResp = await host.Client.SendAsync(TestWebApiHost.WithBearer(
            HttpMethod.Put,
            $"/api/v1/admin/kanji/{createdKanji.Id}",
            editorAuth.AccessToken,
            JsonContent.Create(saveKanji with { MnemonicVi = "Mặt trời mọc buổi sớm" }),
            etag1));
        Assert.Equal(HttpStatusCode.OK, updateResp.StatusCode);
        var etag2 = updateResp.Headers.ETag!.Tag;

        var submitResp = await host.Client.SendAsync(TestWebApiHost.WithBearer(
            HttpMethod.Post,
            $"/api/v1/admin/kanji/{createdKanji.Id}/submit-review",
            editorAuth.AccessToken,
            ifMatch: etag2));
        Assert.Equal(HttpStatusCode.OK, submitResp.StatusCode);
        var etag3 = submitResp.Headers.ETag!.Tag;

        var publishResp = await host.Client.SendAsync(TestWebApiHost.WithBearer(
            HttpMethod.Post,
            $"/api/v1/admin/kanji/{createdKanji.Id}/publish",
            editorAuth.AccessToken,
            ifMatch: etag3));
        Assert.Equal(HttpStatusCode.OK, publishResp.StatusCode);
        var etag4 = publishResp.Headers.ETag!.Tag;

        var archiveResp = await host.Client.SendAsync(TestWebApiHost.WithBearer(
            HttpMethod.Post,
            $"/api/v1/admin/kanji/{createdKanji.Id}/archive",
            editorAuth.AccessToken,
            ifMatch: etag4));
        Assert.Equal(HttpStatusCode.OK, archiveResp.StatusCode);

        // 2. Admin thực hiện đủ 3 thao tác ghi trên AdminUserController
        var rolesResp = await host.Client.SendAsync(TestWebApiHost.WithBearer(
            HttpMethod.Put,
            $"/api/v1/admin/users/{learner.Id}/roles",
            adminAuth.AccessToken,
            JsonContent.Create(new UpdateUserRolesRequest([RoleIds.User, RoleIds.Editor]))));
        Assert.Equal(HttpStatusCode.OK, rolesResp.StatusCode);

        var lockResp = await host.Client.SendAsync(TestWebApiHost.WithBearer(
            HttpMethod.Patch,
            $"/api/v1/admin/users/{learner.Id}/status",
            adminAuth.AccessToken,
            JsonContent.Create(new { status = "Locked" })));
        Assert.Equal(HttpStatusCode.OK, lockResp.StatusCode);

        var unlockResp = await host.Client.SendAsync(TestWebApiHost.WithBearer(
            HttpMethod.Patch,
            $"/api/v1/admin/users/{learner.Id}/status",
            adminAuth.AccessToken,
            JsonContent.Create(new { status = "Active" })));
        Assert.Equal(HttpStatusCode.OK, unlockResp.StatusCode);

        // 3. Phân quyền chặt chẽ trên GET /api/v1/admin/audit-logs
        Assert.Equal(HttpStatusCode.Unauthorized, (await host.Client.GetAsync("/api/v1/admin/audit-logs")).StatusCode);
        Assert.Equal(
            HttpStatusCode.Forbidden,
            (await host.Client.SendAsync(TestWebApiHost.WithBearer(HttpMethod.Get, "/api/v1/admin/audit-logs", learnerAuth.AccessToken))).StatusCode);
        Assert.Equal(
            HttpStatusCode.Forbidden,
            (await host.Client.SendAsync(TestWebApiHost.WithBearer(HttpMethod.Get, "/api/v1/admin/audit-logs", editorAuth.AccessToken))).StatusCode);

        // 4. Admin truy vấn toàn bộ 8 bản ghi AuditLog
        var allResp = await host.Client.SendAsync(TestWebApiHost.WithBearer(
            HttpMethod.Get,
            "/api/v1/admin/audit-logs?page=1&pageSize=20",
            adminAuth.AccessToken));
        Assert.Equal(HttpStatusCode.OK, allResp.StatusCode);
        var allLogs = (await allResp.Content.ReadFromJsonAsync<PagedResult<AuditLogDto>>(TestWebApiHost.JsonOptions))!;
        Assert.Equal(8, allLogs.TotalItems);

        var recordedActions = allLogs.Items.Select(x => x.Action).ToHashSet(StringComparer.Ordinal);
        var expectedActions = new HashSet<string>(StringComparer.Ordinal)
        {
            "CREATE_KANJI",
            "UPDATE_KANJI",
            "SUBMIT_REVIEW_KANJI",
            "PUBLISH_KANJI",
            "ARCHIVE_KANJI",
            "UPDATE_USER_ROLES",
            "LOCK_USER",
            "UNLOCK_USER"
        };
        Assert.Equal(expectedActions, recordedActions);

        // 5. Lọc theo entityType và actorUserId + tham số sai
        var kanjiLogsResp = await host.Client.SendAsync(TestWebApiHost.WithBearer(
            HttpMethod.Get,
            "/api/v1/admin/audit-logs?entityType=Kanji",
            adminAuth.AccessToken));
        var kanjiLogs = (await kanjiLogsResp.Content.ReadFromJsonAsync<PagedResult<AuditLogDto>>(TestWebApiHost.JsonOptions))!;
        Assert.Equal(5, kanjiLogs.TotalItems);
        Assert.All(kanjiLogs.Items, item =>
        {
            Assert.Equal("Kanji", item.EntityType);
            Assert.Equal(editor.Id, item.ActorUserId);
        });

        var adminActorResp = await host.Client.SendAsync(TestWebApiHost.WithBearer(
            HttpMethod.Get,
            $"/api/v1/admin/audit-logs?actorUserId={admin.Id}",
            adminAuth.AccessToken));
        var adminActorLogs = (await adminActorResp.Content.ReadFromJsonAsync<PagedResult<AuditLogDto>>(TestWebApiHost.JsonOptions))!;
        Assert.Equal(3, adminActorLogs.TotalItems);
        Assert.All(adminActorLogs.Items, item =>
        {
            Assert.Equal("User", item.EntityType);
            Assert.Equal(admin.Id, item.ActorUserId);
        });

        var invalidPageResp = await host.Client.SendAsync(TestWebApiHost.WithBearer(
            HttpMethod.Get,
            "/api/v1/admin/audit-logs?page=0",
            adminAuth.AccessToken));
        Assert.Equal(HttpStatusCode.BadRequest, invalidPageResp.StatusCode);

        // 6. FR-013 AC-02: Không hỗ trợ PUT / PATCH / POST / DELETE trên /audit-logs
        foreach (var verb in new[] { HttpMethod.Post, HttpMethod.Put, HttpMethod.Patch, HttpMethod.Delete })
        {
            var mutateCollection = await host.Client.SendAsync(TestWebApiHost.WithBearer(verb, "/api/v1/admin/audit-logs", adminAuth.AccessToken));
            Assert.Equal(HttpStatusCode.MethodNotAllowed, mutateCollection.StatusCode);

            var mutateItem = await host.Client.SendAsync(TestWebApiHost.WithBearer(verb, "/api/v1/admin/audit-logs/1", adminAuth.AccessToken));
            Assert.Equal(HttpStatusCode.NotFound, mutateItem.StatusCode);
        }
    }
}
