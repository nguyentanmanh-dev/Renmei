using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Renmei.Application.Features.Kanji;
using Renmei.Application.Features.KanjiAdmin;
using Renmei.Domain.Enums;
using Renmei.Domain.Users;
using Renmei.Infrastructure.Persistence;
using Renmei.Integration.Tests.Infrastructure;

namespace Renmei.Integration.Tests.KanjiAdmin;

[Collection(SqlServerIntegrationCollection.CollectionName)]
public sealed class KanjiRevisionSqlServerIntegrationTests(SqlServerDatabaseFixture fixture)
{
    private const string StrongPassword = "RenmeiRevision#2026";
    private static readonly DateTimeOffset BaseClock = new(2026, 12, 27, 8, 0, 0, TimeSpan.Zero);

    [Fact]
    [Trait("Category", "SqlServerIntegration")]
    [Trait("Requirement", "FR-010")]
    [Trait("Requirement", "FR-005")]
    [Trait("Requirement", "FR-013")]
    [Trait("Requirement", "NFR-002")]
    public async Task Published_Kanji_edits_save_JSON_snapshots_increment_Version_and_rollback_restores_content_over_HTTP_on_SqlServer()
    {
        await fixture.ResetDatabaseStateAsync(BaseClock);
        using var client = fixture.Factory.CreateClient();

        var learner = await fixture.Factory.SeedUserAsync("rev.learner@renmei.vn", StrongPassword, roleIds: [RoleIds.User]);
        var editor = await fixture.Factory.SeedUserAsync("rev.editor@renmei.vn", StrongPassword, roleIds: [RoleIds.Editor]);
        var admin = await fixture.Factory.SeedUserAsync("rev.admin@renmei.vn", StrongPassword, roleIds: [RoleIds.Admin]);

        var learnerAuth = await fixture.Factory.LoginAsync(client, learner.Email, StrongPassword);
        var editorAuth = await fixture.Factory.LoginAsync(client, editor.Email, StrongPassword);
        var adminAuth = await fixture.Factory.LoginAsync(client, admin.Email, StrongPassword);

        // 1. Tạo bản Draft đủ media -> SubmitReview -> Publish (v1, chưa phát sinh KanjiRevision)
        var v1Payload = new SaveKanjiRequest(
            Character: "森",
            JlptLevel: 5,
            StrokeCount: 12,
            Radical: "木",
            MnemonicVi: "Ba cái cây tụ lại thành khu rừng rậm (v1)",
            MnemonicImageUrl: "https://cdn.renmei.app/media/n5/image/68ee-v1.webp",
            StrokeOrderAnimationUrl: "https://cdn.renmei.app/media/n5/stroke/68ee-v1.gif",
            AudioUrl: "https://cdn.renmei.app/media/n5/audio/68ee-v1.mp3",
            SourceId: null,
            Readings:
            [
                new SaveReadingRequest(ReadingType.On, "シン", "shin"),
                new SaveReadingRequest(ReadingType.Kun, "もり", "mori")
            ],
            Meanings:
            [
                new SaveMeaningRequest("vi", MeaningType.HanViet, "SÂM", 0),
                new SaveMeaningRequest("vi", MeaningType.Meaning, "khu rừng", 1)
            ],
            ExampleWords:
            [
                new SaveExampleWordRequest("森林", "しんりん", "rừng rậm", "森林を守ります。")
            ]);

        int kanjiId;
        string etag;
        using (var createResp = await client.SendAsync(RenmeiWebApplicationFactory.WithBearer(
                   HttpMethod.Post, "/api/v1/admin/kanji", editorAuth.AccessToken, JsonContent.Create(v1Payload))))
        {
            Assert.Equal(HttpStatusCode.Created, createResp.StatusCode);
            etag = createResp.Headers.ETag!.Tag;
            kanjiId = (await createResp.Content.ReadFromJsonAsync<KanjiAdminDetailDto>(RenmeiWebApplicationFactory.JsonOptions))!.Id;
        }

        using (var submitResp = await client.SendAsync(RenmeiWebApplicationFactory.WithBearer(
                   HttpMethod.Post, $"/api/v1/admin/kanji/{kanjiId}/submit-review", editorAuth.AccessToken, ifMatch: etag)))
        {
            Assert.Equal(HttpStatusCode.OK, submitResp.StatusCode);
            etag = submitResp.Headers.ETag!.Tag;
        }

        using (var publishResp = await client.SendAsync(RenmeiWebApplicationFactory.WithBearer(
                   HttpMethod.Post, $"/api/v1/admin/kanji/{kanjiId}/publish", adminAuth.AccessToken, ifMatch: etag)))
        {
            Assert.Equal(HttpStatusCode.OK, publishResp.StatusCode);
            etag = publishResp.Headers.ETag!.Tag;
            var pubDto = await publishResp.Content.ReadFromJsonAsync<KanjiAdminDetailDto>(RenmeiWebApplicationFactory.JsonOptions);
            Assert.Equal(1, pubDto!.Version);
        }

        // 2. Sửa chữ đã Published lần 1 (v1 -> v2) và lần 2 (v2 -> v3) -> SQL Server lưu bản chụp v1, v2 kèm tăng ETag rowversion
        var v2Payload = v1Payload with
        {
            JlptLevel = 4,
            MnemonicVi = "Khu rừng — bản v2",
            Meanings = [new SaveMeaningRequest("vi", MeaningType.HanViet, "SÂM V2", 0)]
        };

        string staleEtagBeforeV2 = etag;
        using (var edit1Resp = await client.SendAsync(RenmeiWebApplicationFactory.WithBearer(
                   HttpMethod.Put, $"/api/v1/admin/kanji/{kanjiId}", editorAuth.AccessToken, JsonContent.Create(v2Payload), ifMatch: etag)))
        {
            Assert.Equal(HttpStatusCode.OK, edit1Resp.StatusCode);
            etag = edit1Resp.Headers.ETag!.Tag;
            Assert.NotEqual(staleEtagBeforeV2, etag);
            var dto = await edit1Resp.Content.ReadFromJsonAsync<KanjiAdminDetailDto>(RenmeiWebApplicationFactory.JsonOptions);
            Assert.Equal(2, dto!.Version);
        }

        var v3Payload = v2Payload with
        {
            MnemonicVi = "Khu rừng — bản v3 (sai cần rollback)",
            Readings = [new SaveReadingRequest(ReadingType.On, "シン", "shin")],
            ExampleWords = [new SaveExampleWordRequest("青森", "あおもり", "tỉnh Aomori", "青森へ行きます。")]
        };

        using (var edit2Resp = await client.SendAsync(RenmeiWebApplicationFactory.WithBearer(
                   HttpMethod.Put, $"/api/v1/admin/kanji/{kanjiId}", adminAuth.AccessToken, JsonContent.Create(v3Payload), ifMatch: etag)))
        {
            Assert.Equal(HttpStatusCode.OK, edit2Resp.StatusCode);
            etag = edit2Resp.Headers.ETag!.Tag;
            var dto = await edit2Resp.Content.ReadFromJsonAsync<KanjiAdminDetailDto>(RenmeiWebApplicationFactory.JsonOptions);
            Assert.Equal(3, dto!.Version);
        }

        // 3. Tra cứu lịch sử GET /revisions và GET /revisions/1
        using (var listRevResp = await client.SendAsync(RenmeiWebApplicationFactory.WithBearer(
                   HttpMethod.Get, $"/api/v1/admin/kanji/{kanjiId}/revisions", editorAuth.AccessToken)))
        {
            Assert.Equal(HttpStatusCode.OK, listRevResp.StatusCode);
            var revisions = await listRevResp.Content.ReadFromJsonAsync<IReadOnlyList<KanjiRevisionDto>>(RenmeiWebApplicationFactory.JsonOptions);
            Assert.Equal([2, 1], revisions!.Select(r => r.Version));
        }

        using (var getRev1Resp = await client.SendAsync(RenmeiWebApplicationFactory.WithBearer(
                   HttpMethod.Get, $"/api/v1/admin/kanji/{kanjiId}/revisions/1", editorAuth.AccessToken)))
        {
            Assert.Equal(HttpStatusCode.OK, getRev1Resp.StatusCode);
            var rev1 = await getRev1Resp.Content.ReadFromJsonAsync<KanjiRevisionDto>(RenmeiWebApplicationFactory.JsonOptions);
            Assert.Equal(1, rev1!.Version);
            Assert.Contains("Ba cái cây tụ lại thành khu rừng rậm (v1)", rev1.ContentJson);
        }

        // 4. Kiểm tra RBAC + ETag Concurrency trên endpoint Rollback
        using (var anonRollback = await client.PostAsync($"/api/v1/admin/kanji/{kanjiId}/revisions/1/rollback", null))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, anonRollback.StatusCode);
        }

        using (var learnerRollback = await client.SendAsync(RenmeiWebApplicationFactory.WithBearer(
                   HttpMethod.Post, $"/api/v1/admin/kanji/{kanjiId}/revisions/1/rollback", learnerAuth.AccessToken, ifMatch: etag)))
        {
            Assert.Equal(HttpStatusCode.Forbidden, learnerRollback.StatusCode);
        }

        using (var missingIfMatch = await client.SendAsync(RenmeiWebApplicationFactory.WithBearer(
                   HttpMethod.Post, $"/api/v1/admin/kanji/{kanjiId}/revisions/1/rollback", editorAuth.AccessToken)))
        {
            Assert.Equal(HttpStatusCode.PreconditionRequired, missingIfMatch.StatusCode);
        }

        using (var staleIfMatch = await client.SendAsync(RenmeiWebApplicationFactory.WithBearer(
                   HttpMethod.Post, $"/api/v1/admin/kanji/{kanjiId}/revisions/1/rollback", editorAuth.AccessToken, ifMatch: staleEtagBeforeV2)))
        {
            Assert.Equal(HttpStatusCode.PreconditionFailed, staleIfMatch.StatusCode);
        }

        using (var missingVersion = await client.SendAsync(RenmeiWebApplicationFactory.WithBearer(
                   HttpMethod.Post, $"/api/v1/admin/kanji/{kanjiId}/revisions/99/rollback", editorAuth.AccessToken, ifMatch: etag)))
        {
            Assert.Equal(HttpStatusCode.NotFound, missingVersion.StatusCode);
            var problem = await missingVersion.Content.ReadFromJsonAsync<ProblemDetails>(RenmeiWebApplicationFactory.JsonOptions);
            Assert.Equal("kanji-revision-not-found", problem!.Type);
        }

        // 5. Editor thực hiện Rollback về v1 với If-Match hợp lệ -> 200 OK, Version tăng lên v4, nội dung khớp hệt v1
        using (var rollbackResp = await client.SendAsync(RenmeiWebApplicationFactory.WithBearer(
                   HttpMethod.Post,
                   $"/api/v1/admin/kanji/{kanjiId}/revisions/1/rollback",
                   editorAuth.AccessToken,
                   JsonContent.Create(new RollbackKanjiRevisionRequest("Bản v3 nhập nhầm ví dụ")),
                   ifMatch: etag)))
        {
            Assert.Equal(HttpStatusCode.OK, rollbackResp.StatusCode);
            var newEtag = rollbackResp.Headers.ETag!.Tag;
            Assert.NotEqual(etag, newEtag);

            var rolledDto = await rollbackResp.Content.ReadFromJsonAsync<KanjiAdminDetailDto>(RenmeiWebApplicationFactory.JsonOptions);
            Assert.Equal(4, rolledDto!.Version);
            Assert.Equal(KanjiStatus.Published, rolledDto.Status);
            Assert.Equal(5, rolledDto.JlptLevel);
            Assert.Equal("Ba cái cây tụ lại thành khu rừng rậm (v1)", rolledDto.MnemonicVi);
            Assert.Equal(2, rolledDto.Readings.Count);
            Assert.Equal(2, rolledDto.Meanings.Count);
            Assert.Equal("森林", rolledDto.ExampleWords[0].Word);
        }

        // 6. Học viên tra cứu công khai GET /api/v1/kanji/{id} nhận ngay nội dung đã khôi phục từ v1
        using (var learnerCardResp = await client.SendAsync(RenmeiWebApplicationFactory.WithBearer(
                   HttpMethod.Get, $"/api/v1/kanji/{kanjiId}", learnerAuth.AccessToken)))
        {
            Assert.Equal(HttpStatusCode.OK, learnerCardResp.StatusCode);
            var learnerCard = await learnerCardResp.Content.ReadFromJsonAsync<KanjiDetailDto>(RenmeiWebApplicationFactory.JsonOptions);
            Assert.Equal("Ba cái cây tụ lại thành khu rừng rậm (v1)", learnerCard!.MnemonicVi);
            Assert.Equal(2, learnerCard.Readings.Count);
            Assert.Equal("森林", learnerCard.ExampleWords[0].Word);
        }

        // 7. Xác minh trực tiếp trên SQL Server: KanjiRevisions có đủ [v3, v2, v1], AuditLogs có ROLLBACK_KANJI và bảng KanjiRevisions là append-only
        using var verifyScope = fixture.Factory.Services.CreateScope();
        var db = verifyScope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        var persistedRevisions = await db.KanjiRevisions
            .Where(r => r.KanjiId == kanjiId)
            .OrderByDescending(r => r.Version)
            .ToListAsync();

        Assert.Equal([3, 2, 1], persistedRevisions.Select(r => r.Version));
        Assert.All(persistedRevisions, r => Assert.Equal(DateTimeKind.Utc, r.CreatedAt.Kind));
        Assert.Contains("bản v3 (sai cần rollback)", persistedRevisions[0].ContentJson);

        var rollbackAudit = await db.AuditLogs
            .AsNoTracking()
            .SingleAsync(a => a.Action == "ROLLBACK_KANJI" && a.EntityId == kanjiId.ToString());
        Assert.Equal(editor.Id, rollbackAudit.ActorUserId);
        Assert.Contains("\"fromVersion\":3", rollbackAudit.DetailsJson, StringComparison.Ordinal);
        Assert.Contains("\"rolledBackToVersion\":1", rollbackAudit.DetailsJson, StringComparison.Ordinal);
        Assert.Contains("\"newVersion\":4", rollbackAudit.DetailsJson, StringComparison.Ordinal);

        // Chặn xóa/sửa trực tiếp KanjiRevisions qua EF Core
        db.KanjiRevisions.Remove(persistedRevisions[0]);
        await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
    }
}
