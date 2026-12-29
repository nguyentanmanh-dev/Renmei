using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Renmei.Application.Abstractions;
using Renmei.Application.Common;
using Renmei.Application.Features.Auditing;
using Renmei.Application.Features.Auth;
using Renmei.Application.Features.KanjiAdmin;
using Renmei.Application.Features.UserAdmin;
using Renmei.Domain.Enums;
using Renmei.Domain.Users;
using Renmei.Infrastructure.Persistence;
using Renmei.Integration.Tests.Infrastructure;
using Renmei.WebApi.Common;

namespace Renmei.Integration.Tests.Auditing;

[Collection(SqlServerIntegrationCollection.CollectionName)]
public sealed class AuditLogTransactionSqlServerIntegrationTests(SqlServerDatabaseFixture fixture)
{
    private const string StrongPassword = "RenmeiAuditTx#2026";
    private static readonly DateTimeOffset BaseClock = new(2026, 12, 29, 8, 0, 0, TimeSpan.Zero);

    private sealed class FixedActorCurrentUser(Guid userId) : ICurrentUser
    {
        public Guid? UserId => userId;
        public string? IpAddress => "127.0.0.1";
    }

    [Fact]
    [Trait("Category", "SqlServerIntegration")]
    [Trait("Requirement", "FR-013")]
    [Trait("Requirement", "NFR-004")]
    public async Task All_11_admin_write_actions_commit_entity_changes_and_AuditLogs_atomically_on_SqlServer()
    {
        await fixture.ResetDatabaseStateAsync(BaseClock);
        using var client = fixture.Factory.CreateClient();

        var editor = await fixture.Factory.SeedUserAsync("audit.editor@renmei.vn", StrongPassword, roleIds: [RoleIds.Editor]);
        var admin = await fixture.Factory.SeedUserAsync("audit.admin@renmei.vn", StrongPassword, roleIds: [RoleIds.Admin]);
        var targetUser = await fixture.Factory.SeedUserAsync("audit.target@renmei.vn", StrongPassword, roleIds: [RoleIds.User]);

        var editorAuth = await fixture.Factory.LoginAsync(client, editor.Email, StrongPassword);
        var adminAuth = await fixture.Factory.LoginAsync(client, admin.Email, StrongPassword);

        var kanjiPayload = BuildCompleteKanjiPayload("風", "PHONG", "フウ");

        // 1. CREATE_KANJI
        int kanjiId;
        string etag;
        using (var createResp = await client.SendAsync(RenmeiWebApplicationFactory.WithBearer(
                   HttpMethod.Post, "/api/v1/admin/kanji", editorAuth.AccessToken, JsonContent.Create(kanjiPayload))))
        {
            Assert.Equal(HttpStatusCode.Created, createResp.StatusCode);
            etag = createResp.Headers.ETag!.Tag;
            kanjiId = (await createResp.Content.ReadFromJsonAsync<KanjiAdminDetailDto>(RenmeiWebApplicationFactory.JsonOptions))!.Id;
        }

        // 2. UPDATE_KANJI (Draft)
        using (var updateDraftResp = await client.SendAsync(RenmeiWebApplicationFactory.WithBearer(
                   HttpMethod.Put,
                   $"/api/v1/admin/kanji/{kanjiId}",
                   editorAuth.AccessToken,
                   JsonContent.Create(kanjiPayload with { MnemonicVi = "Cơn gió mát — v1" }),
                   ifMatch: etag)))
        {
            Assert.Equal(HttpStatusCode.OK, updateDraftResp.StatusCode);
            etag = updateDraftResp.Headers.ETag!.Tag;
        }

        // 3. SUBMIT_REVIEW_KANJI
        using (var submitResp = await client.SendAsync(RenmeiWebApplicationFactory.WithBearer(
                   HttpMethod.Post, $"/api/v1/admin/kanji/{kanjiId}/submit-review", editorAuth.AccessToken, ifMatch: etag)))
        {
            Assert.Equal(HttpStatusCode.OK, submitResp.StatusCode);
            etag = submitResp.Headers.ETag!.Tag;
        }

        // 4. RETURN_DRAFT_KANJI
        using (var returnResp = await client.SendAsync(RenmeiWebApplicationFactory.WithBearer(
                   HttpMethod.Post,
                   $"/api/v1/admin/kanji/{kanjiId}/return-draft",
                   adminAuth.AccessToken,
                   JsonContent.Create(new ReturnDraftKanjiRequest("Kiểm tra lại gợi nhớ")),
                   ifMatch: etag)))
        {
            Assert.Equal(HttpStatusCode.OK, returnResp.StatusCode);
            etag = returnResp.Headers.ETag!.Tag;
        }

        // Gửi duyệt lại rồi 5. PUBLISH_KANJI
        using (var resubmitResp = await client.SendAsync(RenmeiWebApplicationFactory.WithBearer(
                   HttpMethod.Post, $"/api/v1/admin/kanji/{kanjiId}/submit-review", editorAuth.AccessToken, ifMatch: etag)))
        {
            Assert.Equal(HttpStatusCode.OK, resubmitResp.StatusCode);
            etag = resubmitResp.Headers.ETag!.Tag;
        }

        using (var publishResp = await client.SendAsync(RenmeiWebApplicationFactory.WithBearer(
                   HttpMethod.Post, $"/api/v1/admin/kanji/{kanjiId}/publish", adminAuth.AccessToken, ifMatch: etag)))
        {
            Assert.Equal(HttpStatusCode.OK, publishResp.StatusCode);
            etag = publishResp.Headers.ETag!.Tag;
        }

        // Sửa Published (v1 -> v2) rồi 6. ROLLBACK_KANJI (v2 -> v1 thành v3)
        using (var updatePubResp = await client.SendAsync(RenmeiWebApplicationFactory.WithBearer(
                   HttpMethod.Put,
                   $"/api/v1/admin/kanji/{kanjiId}",
                   editorAuth.AccessToken,
                   JsonContent.Create(kanjiPayload with { MnemonicVi = "Cơn gió — v2" }),
                   ifMatch: etag)))
        {
            Assert.Equal(HttpStatusCode.OK, updatePubResp.StatusCode);
            etag = updatePubResp.Headers.ETag!.Tag;
        }

        using (var rollbackResp = await client.SendAsync(RenmeiWebApplicationFactory.WithBearer(
                   HttpMethod.Post,
                   $"/api/v1/admin/kanji/{kanjiId}/revisions/1/rollback",
                   adminAuth.AccessToken,
                   JsonContent.Create(new RollbackKanjiRevisionRequest("Khôi phục v1")),
                   ifMatch: etag)))
        {
            Assert.Equal(HttpStatusCode.OK, rollbackResp.StatusCode);
            etag = rollbackResp.Headers.ETag!.Tag;
        }

        // 7. ARCHIVE_KANJI
        using (var archiveResp = await client.SendAsync(RenmeiWebApplicationFactory.WithBearer(
                   HttpMethod.Post, $"/api/v1/admin/kanji/{kanjiId}/archive", adminAuth.AccessToken, ifMatch: etag)))
        {
            Assert.Equal(HttpStatusCode.OK, archiveResp.StatusCode);
        }

        // 8..11. UPDATE_USER_ROLES -> LOCK_USER -> UNLOCK_USER -> DELETE_USER
        using (var rolesResp = await client.SendAsync(RenmeiWebApplicationFactory.WithBearer(
                   HttpMethod.Put,
                   $"/api/v1/admin/users/{targetUser.Id}/roles",
                   adminAuth.AccessToken,
                   JsonContent.Create(new UpdateUserRolesRequest([RoleIds.User, RoleIds.Editor])))))
        {
            Assert.Equal(HttpStatusCode.OK, rolesResp.StatusCode);
        }

        using (var lockResp = await client.SendAsync(RenmeiWebApplicationFactory.WithBearer(
                   HttpMethod.Patch,
                   $"/api/v1/admin/users/{targetUser.Id}/status",
                   adminAuth.AccessToken,
                   JsonContent.Create(new UpdateUserStatusRequest(UserStatus.Locked)))))
        {
            Assert.Equal(HttpStatusCode.OK, lockResp.StatusCode);
        }

        using (var unlockResp = await client.SendAsync(RenmeiWebApplicationFactory.WithBearer(
                   HttpMethod.Patch,
                   $"/api/v1/admin/users/{targetUser.Id}/status",
                   adminAuth.AccessToken,
                   JsonContent.Create(new UpdateUserStatusRequest(UserStatus.Active)))))
        {
            Assert.Equal(HttpStatusCode.OK, unlockResp.StatusCode);
        }

        using (var deleteResp = await client.SendAsync(RenmeiWebApplicationFactory.WithBearer(
                   HttpMethod.Delete,
                   $"/api/v1/admin/users/{targetUser.Id}",
                   adminAuth.AccessToken)))
        {
            Assert.Equal(HttpStatusCode.OK, deleteResp.StatusCode);
        }

        // Kiểm chứng đầy đủ toàn bộ 11 mã Action AuditLog chuẩn UTC qua GET /api/v1/admin/audit-logs
        using var listAuditResp = await client.SendAsync(RenmeiWebApplicationFactory.WithBearer(
            HttpMethod.Get, "/api/v1/admin/audit-logs?page=1&pageSize=50", adminAuth.AccessToken));
        Assert.Equal(HttpStatusCode.OK, listAuditResp.StatusCode);

        var page = (await listAuditResp.Content.ReadFromJsonAsync<PagedResult<AuditLogDto>>(RenmeiWebApplicationFactory.JsonOptions))!;
        Assert.Equal(13, page.TotalItems);

        var distinctActions = page.Items.Select(a => a.Action).ToHashSet(StringComparer.Ordinal);
        Assert.Equal(
            new HashSet<string>(StringComparer.Ordinal)
            {
                "CREATE_KANJI",
                "UPDATE_KANJI",
                "SUBMIT_REVIEW_KANJI",
                "RETURN_DRAFT_KANJI",
                "PUBLISH_KANJI",
                "ROLLBACK_KANJI",
                "ARCHIVE_KANJI",
                "UPDATE_USER_ROLES",
                "LOCK_USER",
                "UNLOCK_USER",
                "DELETE_USER"
            },
            distinctActions);
    }

    [Fact]
    [Trait("Category", "SqlServerIntegration")]
    [Trait("Requirement", "FR-013")]
    [Trait("Requirement", "NFR-004")]
    public async Task Mid_transaction_AuditLog_failure_rolls_back_all_Admin_entity_mutations_and_RefreshToken_revocations_with_zero_orphan_records()
    {
        await fixture.ResetDatabaseStateAsync(BaseClock);
        using var client = fixture.Factory.CreateClient();

        var admin = await fixture.Factory.SeedUserAsync("tx.admin@renmei.vn", StrongPassword, roleIds: [RoleIds.Admin]);
        var learner = await fixture.Factory.SeedUserAsync("tx.learner@renmei.vn", StrongPassword, roleIds: [RoleIds.User]);

        var adminAuth = await fixture.Factory.LoginAsync(client, admin.Email, StrongPassword);
        var learnerAuth = await fixture.Factory.LoginAsync(client, learner.Email, StrongPassword);

        // Khởi tạo sẵn 1 chữ Kanji ở trạng thái Published (v2, đã có bản chụp v1) và 1 chữ Draft trước khi bật trigger lỗi
        var (publishedId, publishedEtag) = await CreateAndPublishKanjiAsync(client, adminAuth.AccessToken, "雪", "TUYẾT", "セツ");
        using (var bumpV2 = await client.SendAsync(RenmeiWebApplicationFactory.WithBearer(
                   HttpMethod.Put,
                   $"/api/v1/admin/kanji/{publishedId}",
                   adminAuth.AccessToken,
                   JsonContent.Create(BuildCompleteKanjiPayload("雪", "TUYẾT", "セツ") with { MnemonicVi = "Tuyết trắng v2" }),
                   ifMatch: publishedEtag)))
        {
            Assert.Equal(HttpStatusCode.OK, bumpV2.StatusCode);
            publishedEtag = bumpV2.Headers.ETag!.Tag;
        }

        int draftKanjiId;
        string draftEtag;
        using (var draftResp = await client.SendAsync(RenmeiWebApplicationFactory.WithBearer(
                   HttpMethod.Post,
                   "/api/v1/admin/kanji",
                   adminAuth.AccessToken,
                   JsonContent.Create(BuildCompleteKanjiPayload("雲", "VÂN", "ウン")))))
        {
            Assert.Equal(HttpStatusCode.Created, draftResp.StatusCode);
            draftEtag = draftResp.Headers.ETag!.Tag;
            draftKanjiId = (await draftResp.Content.ReadFromJsonAsync<KanjiAdminDetailDto>(RenmeiWebApplicationFactory.JsonOptions))!.Id;
        }

        int baselineKanjiCount;
        int baselineReadingsCount;
        int baselineMeaningsCount;
        int baselineExamplesCount;
        int baselineRevisionsCount;
        int baselineAuditCount;

        using (var baselineScope = fixture.Factory.Services.CreateScope())
        {
            var db = baselineScope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            baselineKanjiCount = await db.Kanji.CountAsync();
            baselineReadingsCount = await db.KanjiReadings.CountAsync();
            baselineMeaningsCount = await db.KanjiMeanings.CountAsync();
            baselineExamplesCount = await db.ExampleWords.CountAsync();
            baselineRevisionsCount = await db.KanjiRevisions.CountAsync();
            baselineAuditCount = await db.AuditLogs.CountAsync();

            // Gắn trigger T-SQL từ chối mọi lệnh INSERT vào [AuditLogs] để mô phỏng lỗi giữa chừng ngay bước cuối Transaction
            await db.Database.ExecuteSqlRawAsync("""
                CREATE TRIGGER [TR_IntTest_RejectAuditInsert]
                ON [AuditLogs]
                AFTER INSERT
                AS
                BEGIN
                    SET NOCOUNT ON;
                    THROW 51099, 'Simulated mid-transaction AuditLog persistence failure.', 1;
                END;
                """);
        }

        try
        {
            // 1. CREATE_KANJI (có 2 lần SaveChangesAsync: lần 1 đã INSERT Kanji + Readings/Meanings/Examples, lần 2 INSERT AuditLogs bị ném lỗi -> phải rollback sạch cả lần 1!)
            using (var failedCreate = await client.SendAsync(RenmeiWebApplicationFactory.WithBearer(
                       HttpMethod.Post,
                       "/api/v1/admin/kanji",
                       adminAuth.AccessToken,
                       JsonContent.Create(BuildCompleteKanjiPayload("雷", "LÔI", "ライ")))))
            {
                Assert.Equal(HttpStatusCode.InternalServerError, failedCreate.StatusCode);
            }

            // 2. UPDATE_KANJI trên chữ Published (có sửa Kanji + thêm KanjiRevisions + thêm AuditLogs -> phải rollback toàn bộ)
            using (var failedUpdatePub = await client.SendAsync(RenmeiWebApplicationFactory.WithBearer(
                       HttpMethod.Put,
                       $"/api/v1/admin/kanji/{publishedId}",
                       adminAuth.AccessToken,
                       JsonContent.Create(BuildCompleteKanjiPayload("雪", "TUYẾT", "セツ") with { MnemonicVi = "Bản sửa lỗi không được phép lọt vào DB" }),
                       ifMatch: publishedEtag)))
            {
                Assert.Equal(HttpStatusCode.InternalServerError, failedUpdatePub.StatusCode);
            }

            // 3. ROLLBACK_KANJI, SUBMIT_REVIEW_KANJI, ARCHIVE_KANJI
            using (var failedRollback = await client.SendAsync(RenmeiWebApplicationFactory.WithBearer(
                       HttpMethod.Post,
                       $"/api/v1/admin/kanji/{publishedId}/revisions/1/rollback",
                       adminAuth.AccessToken,
                       ifMatch: publishedEtag)))
            {
                Assert.Equal(HttpStatusCode.InternalServerError, failedRollback.StatusCode);
            }

            using (var failedSubmit = await client.SendAsync(RenmeiWebApplicationFactory.WithBearer(
                       HttpMethod.Post,
                       $"/api/v1/admin/kanji/{draftKanjiId}/submit-review",
                       adminAuth.AccessToken,
                       ifMatch: draftEtag)))
            {
                Assert.Equal(HttpStatusCode.InternalServerError, failedSubmit.StatusCode);
            }

            using (var failedArchive = await client.SendAsync(RenmeiWebApplicationFactory.WithBearer(
                       HttpMethod.Post,
                       $"/api/v1/admin/kanji/{publishedId}/archive",
                       adminAuth.AccessToken,
                       ifMatch: publishedEtag)))
            {
                Assert.Equal(HttpStatusCode.InternalServerError, failedArchive.StatusCode);
            }

            // 4. LOCK_USER, UPDATE_USER_ROLES, DELETE_USER (LOCK & DELETE đã chạy ExecuteUpdateAsync thu hồi RefreshTokens trước khi ghi AuditLogs -> phải rollback cả RefreshTokens!)
            using (var failedLock = await client.SendAsync(RenmeiWebApplicationFactory.WithBearer(
                       HttpMethod.Patch,
                       $"/api/v1/admin/users/{learner.Id}/status",
                       adminAuth.AccessToken,
                       JsonContent.Create(new UpdateUserStatusRequest(UserStatus.Locked)))))
            {
                Assert.Equal(HttpStatusCode.InternalServerError, failedLock.StatusCode);
            }

            using (var failedRoles = await client.SendAsync(RenmeiWebApplicationFactory.WithBearer(
                       HttpMethod.Put,
                       $"/api/v1/admin/users/{learner.Id}/roles",
                       adminAuth.AccessToken,
                       JsonContent.Create(new UpdateUserRolesRequest([RoleIds.User, RoleIds.Editor])))))
            {
                Assert.Equal(HttpStatusCode.InternalServerError, failedRoles.StatusCode);
            }

            using (var failedDelete = await client.SendAsync(RenmeiWebApplicationFactory.WithBearer(
                       HttpMethod.Delete,
                       $"/api/v1/admin/users/{learner.Id}",
                       adminAuth.AccessToken)))
            {
                Assert.Equal(HttpStatusCode.InternalServerError, failedDelete.StatusCode);
            }

            // Xác minh tuyệt đối trên SQL Server: KHÔNG CÒN BẤT KỲ BẢN GHI LẺ NÀO ở mọi bảng liên quan!
            using var checkScope = fixture.Factory.Services.CreateScope();
            var db = checkScope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

            Assert.False(await db.Kanji.AsNoTracking().AnyAsync(k => k.Character == "雷"));
            Assert.Equal(baselineKanjiCount, await db.Kanji.CountAsync());
            Assert.Equal(baselineReadingsCount, await db.KanjiReadings.CountAsync());
            Assert.Equal(baselineMeaningsCount, await db.KanjiMeanings.CountAsync());
            Assert.Equal(baselineExamplesCount, await db.ExampleWords.CountAsync());
            Assert.Equal(baselineRevisionsCount, await db.KanjiRevisions.CountAsync());
            Assert.Equal(baselineAuditCount, await db.AuditLogs.CountAsync());

            var intactPublished = await db.Kanji.AsNoTracking().SingleAsync(k => k.Id == publishedId);
            Assert.Equal(KanjiStatus.Published, intactPublished.Status);
            Assert.Equal(2, intactPublished.Version);
            Assert.Equal("Tuyết trắng v2", intactPublished.MnemonicVi);

            var intactDraft = await db.Kanji.AsNoTracking().SingleAsync(k => k.Id == draftKanjiId);
            Assert.Equal(KanjiStatus.Draft, intactDraft.Status);

            var intactLearner = await db.Users.AsNoTracking().Include(u => u.Roles).SingleAsync(u => u.Id == learner.Id);
            Assert.Equal(UserStatus.Active, intactLearner.Status);
            Assert.Null(intactLearner.DeletedAt);
            Assert.Equal([RoleIds.User], intactLearner.Roles.Select(r => r.RoleId));

            var activeLearnerToken = await db.RefreshTokens.AsNoTracking().SingleAsync(t => t.UserId == learner.Id);
            Assert.Null(activeLearnerToken.RevokedAt);
        }
        finally
        {
            using var dropScope = fixture.Factory.Services.CreateScope();
            var db = dropScope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            await db.Database.ExecuteSqlRawAsync("DROP TRIGGER IF EXISTS [TR_IntTest_RejectAuditInsert];");
        }

        // Refresh Token của học viên vẫn xoay vòng bình thường vì giao dịch LOCK_USER/DELETE_USER trước đó đã được rollback hoàn toàn
        using var refreshStillValid = await client.PostAsJsonAsync(
            "/api/v1/auth/refresh",
            new RefreshRequest(learnerAuth.RefreshToken));
        Assert.Equal(HttpStatusCode.OK, refreshStillValid.StatusCode);
    }

    [Fact]
    [Trait("Category", "SqlServerIntegration")]
    [Trait("Requirement", "FR-013")]
    [Trait("Requirement", "NFR-004")]
    public async Task Mid_save_concurrency_and_domain_failures_roll_back_staged_AuditLogs_leaving_zero_orphan_audit_entries()
    {
        await fixture.ResetDatabaseStateAsync(BaseClock);
        using var client = fixture.Factory.CreateClient();

        var admin = await fixture.Factory.SeedUserAsync("race.admin@renmei.vn", StrongPassword, roleIds: [RoleIds.Admin]);
        var adminAuth = await fixture.Factory.LoginAsync(client, admin.Email, StrongPassword);

        var (kanjiId, _) = await CreateAndPublishKanjiAsync(client, adminAuth.AccessToken, "星", "TINH", "セイ");

        int baselineAudits;
        byte[] initialRowVersion;
        using (var initScope = fixture.Factory.Services.CreateScope())
        {
            var db = initScope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            baselineAudits = await db.AuditLogs.CountAsync();
            initialRowVersion = (await db.Kanji.AsNoTracking().SingleAsync(k => k.Id == kanjiId)).RowVersion;
        }

        // Mô phỏng đúng khoảnh khắc xung đột đồng thời giữa chừng lúc SaveChangesAsync:
        // Scope B nạp Kanji với initialRowVersion, nhưng trước khi Scope B commit thì có luồng khác đã cập nhật RowVersion trên SQL Server.
        // Khi đó Scope B ĐÃ chạy qua kiểm tra SequenceEqual trong bộ nhớ, ĐÃ stage KanjiRevision + AuditLog vào ChangeTracker rồi mới chạm DbUpdateConcurrencyException tại SQL Server!
        using (var losingScope = fixture.Factory.Services.CreateScope())
        {
            var losingDb = losingScope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var losingSvc = new AdminKanjiService(losingDb, new FixedActorCurrentUser(admin.Id), fixture.Factory.Clock);

            // Chèn 1 cập nhật SQL trực tiếp làm tăng cột rowversion của bảng [Kanji] ngay sau khi biết initialRowVersion
            // Để kiểm tra đúng nhánh catch (DbUpdateConcurrencyException), ta cập nhật trực tiếp sau khi tạo câu lệnh nhưng dùng cùng expectedVersion?
            // Lưu ý: UpdateAsync tải k từ DB trước khi so khớp expectedVersion; để kích hoạt đúng DbUpdateConcurrencyException tại SaveChangesAsync:
            var trackedBeforeRace = await losingDb.Kanji
                .Include(x => x.Readings)
                .Include(x => x.Meanings)
                .Include(x => x.ExampleWords)
                .SingleAsync(x => x.Id == kanjiId);

            // Luồng khác sửa trực tiếp trên SQL Server làm tăng cột rowversion trong DB, trong khi trackedBeforeRace trong losingDb vẫn giữ initialRowVersion!
            using (var winningScope = fixture.Factory.Services.CreateScope())
            {
                var winningDb = winningScope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
                await winningDb.Database.ExecuteSqlRawAsync(
                    "UPDATE [Kanji] SET [MnemonicVi] = N'Luồng thắng cuộc đã cập nhật trước' WHERE [Id] = {0};",
                    kanjiId);
            }

            // Vì trackedBeforeRace đã nằm trong Identity Map của losingDb với RowVersion = initialRowVersion,
            // FirstOrDefaultAsync trong UpdateAsync trả về trackedBeforeRace (vượt qua SequenceEqual), stage KanjiRevision + UPDATE_KANJI vào AuditLogs,
            // rồi vấp đúng DbUpdateConcurrencyException thật từ SQL Server khi thực thi SaveChangesAsync!
            var losingResult = await losingSvc.UpdateAsync(
                kanjiId,
                initialRowVersion,
                BuildCompleteKanjiPayload("星", "TINH", "セイ") with { MnemonicVi = "Luồng thua cuộc bị rollback" },
                CancellationToken.None);

            Assert.False(losingResult.IsSuccess);
            Assert.Equal(KanjiError.PreconditionFailed, losingResult.Error);
            Assert.Empty(losingDb.ChangeTracker.Entries());
        }

        // Xác minh SQL Server KHÔNG có dòng AuditLog UPDATE_KANJI mồ côi và KHÔNG có dòng KanjiRevision mồ côi nào!
        using var verifyScope = fixture.Factory.Services.CreateScope();
        var verifyDb = verifyScope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        Assert.Equal(baselineAudits, await verifyDb.AuditLogs.CountAsync());
        Assert.Equal(0, await verifyDb.KanjiRevisions.CountAsync(r => r.KanjiId == kanjiId));

        var currentKanji = await verifyDb.Kanji.AsNoTracking().SingleAsync(k => k.Id == kanjiId);
        Assert.Equal("Luồng thắng cuộc đã cập nhật trước", currentKanji.MnemonicVi);
        Assert.Equal(1, currentKanji.Version);
    }

    [Fact]
    [Trait("Category", "SqlServerIntegration")]
    [Trait("Requirement", "FR-013")]
    [Trait("Requirement", "NFR-002")]
    [Trait("Requirement", "NFR-004")]
    public async Task AuditLogs_exposes_no_PUT_PATCH_DELETE_or_POST_endpoints_in_route_table_or_over_HTTP_and_blocks_EF_mutations_on_SqlServer()
    {
        await fixture.ResetDatabaseStateAsync(BaseClock);
        using var client = fixture.Factory.CreateClient();

        var learner = await fixture.Factory.SeedUserAsync("immut.user@renmei.vn", StrongPassword, roleIds: [RoleIds.User]);
        var editor = await fixture.Factory.SeedUserAsync("immut.editor@renmei.vn", StrongPassword, roleIds: [RoleIds.Editor]);
        var admin = await fixture.Factory.SeedUserAsync("immut.admin@renmei.vn", StrongPassword, roleIds: [RoleIds.Admin]);
        var target = await fixture.Factory.SeedUserAsync("immut.target@renmei.vn", StrongPassword, roleIds: [RoleIds.User]);

        var learnerAuth = await fixture.Factory.LoginAsync(client, learner.Email, StrongPassword);
        var editorAuth = await fixture.Factory.LoginAsync(client, editor.Email, StrongPassword);
        var adminAuth = await fixture.Factory.LoginAsync(client, admin.Email, StrongPassword);

        // Tạo 1 bản ghi AuditLog thật thông qua thao tác LOCK_USER hợp lệ
        using (var lockResp = await client.SendAsync(RenmeiWebApplicationFactory.WithBearer(
                   HttpMethod.Patch,
                   $"/api/v1/admin/users/{target.Id}/status",
                   adminAuth.AccessToken,
                   JsonContent.Create(new UpdateUserStatusRequest(UserStatus.Locked)))))
        {
            Assert.Equal(HttpStatusCode.OK, lockResp.StatusCode);
        }

        long auditId;
        using (var readScope = fixture.Factory.Services.CreateScope())
        {
            var db = readScope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            auditId = (await db.AuditLogs.AsNoTracking().SingleAsync()).Id;
        }

        // 1. Kiểm tra trực tiếp bảng định tuyến ASP.NET Core EndpointDataSource của host đang chạy
        var endpointDataSource = fixture.Factory.Services.GetRequiredService<EndpointDataSource>();
        var auditEndpoints = endpointDataSource.Endpoints
            .OfType<RouteEndpoint>()
            .Where(e => e.RoutePattern.RawText is not null
                        && e.RoutePattern.RawText.Contains("audit-log", StringComparison.OrdinalIgnoreCase))
            .ToList();

        var singleAuditEndpoint = Assert.Single(auditEndpoints);
        Assert.Equal("api/v1/admin/audit-logs", singleAuditEndpoint.RoutePattern.RawText);

        var httpMethodMeta = singleAuditEndpoint.Metadata.GetMetadata<HttpMethodMetadata>();
        Assert.NotNull(httpMethodMeta);
        Assert.Equal(["GET"], httpMethodMeta.HttpMethods);

        var authorizeMeta = singleAuditEndpoint.Metadata.GetOrderedMetadata<IAuthorizeData>();
        Assert.Contains(authorizeMeta, a => a.Policy == AuthorizationPolicies.AdminOnly);

        // 2. Bắn request HTTP thật với PUT / PATCH / DELETE / POST trên cả đường dẫn collection lẫn đường dẫn có /{id} cho mọi vai trò
        var forbiddenMethods = new[] { HttpMethod.Put, HttpMethod.Patch, HttpMethod.Delete, HttpMethod.Post };
        var tokens = new string?[] { null, learnerAuth.AccessToken, editorAuth.AccessToken, adminAuth.AccessToken };

        foreach (var token in tokens)
        {
            foreach (var method in forbiddenMethods)
            {
                // Trên /api/v1/admin/audit-logs (chỉ có GET) -> 405 Method Not Allowed
                using (var colReq = CreateOptionalBearerRequest(
                           method,
                           "/api/v1/admin/audit-logs",
                           token,
                           JsonContent.Create(new { action = "TAMPERED" })))
                using (var colResp = await client.SendAsync(colReq))
                {
                    Assert.Equal(HttpStatusCode.MethodNotAllowed, colResp.StatusCode);
                }

                // Trên /api/v1/admin/audit-logs/{id}, /api/v1/audit-logs, /api/v1/audit-logs/{id} -> 404 Not Found (hoàn toàn không tồn tại route!)
                foreach (var nonExistentUrl in new[]
                         {
                             $"/api/v1/admin/audit-logs/{auditId}",
                             "/api/v1/audit-logs",
                             $"/api/v1/audit-logs/{auditId}"
                         })
                {
                    using var itemReq = CreateOptionalBearerRequest(
                        method,
                        nonExistentUrl,
                        token,
                        JsonContent.Create(new { action = "TAMPERED" }));
                    using var itemResp = await client.SendAsync(itemReq);
                    Assert.Equal(HttpStatusCode.NotFound, itemResp.StatusCode);
                }
            }
        }

        // 3. Kiểm chứng tầng Persistence trên SQL Server thật: cố sửa/xóa dòng AuditLogs qua ApplicationDbContext bị chặn InvalidOperationException
        using (var modifyScope = fixture.Factory.Services.CreateScope())
        {
            var db = modifyScope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var tracked = await db.AuditLogs.SingleAsync(a => a.Id == auditId);
            db.Entry(tracked).State = EntityState.Modified;
            await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
        }

        using (var deleteScope = fixture.Factory.Services.CreateScope())
        {
            var db = deleteScope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var tracked = await db.AuditLogs.SingleAsync(a => a.Id == auditId);
            db.AuditLogs.Remove(tracked);
            await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
        }

        // Bản ghi AuditLog trong SQL Server vẫn còn nguyên vẹn 100%
        using (var finalScope = fixture.Factory.Services.CreateScope())
        {
            var db = finalScope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var intact = await db.AuditLogs.AsNoTracking().SingleAsync();
            Assert.Equal(auditId, intact.Id);
            Assert.Equal("LOCK_USER", intact.Action);
            Assert.Equal(admin.Id, intact.ActorUserId);
            Assert.Equal(target.Id.ToString(), intact.EntityId);
        }
    }

    private static HttpRequestMessage CreateOptionalBearerRequest(
        HttpMethod method,
        string url,
        string? accessToken,
        HttpContent? content = null)
        => string.IsNullOrWhiteSpace(accessToken)
            ? new HttpRequestMessage(method, url) { Content = content }
            : RenmeiWebApplicationFactory.WithBearer(method, url, accessToken, content);

    private static SaveKanjiRequest BuildCompleteKanjiPayload(string character, string hanViet, string kana)
    {
        var hex = $"{(int)character[0]:x4}";
        return new SaveKanjiRequest(
            Character: character,
            JlptLevel: 5,
            StrokeCount: 9,
            Radical: character,
            MnemonicVi: $"Gợi nhớ chữ {hanViet}",
            MnemonicImageUrl: $"https://cdn.renmei.app/media/n5/image/{hex}.webp",
            StrokeOrderAnimationUrl: $"https://cdn.renmei.app/media/n5/stroke/{hex}.gif",
            AudioUrl: $"https://cdn.renmei.app/media/n5/audio/{hex}.mp3",
            SourceId: null,
            Readings: [new SaveReadingRequest(ReadingType.On, kana, "romaji")],
            Meanings:
            [
                new SaveMeaningRequest("vi", MeaningType.HanViet, hanViet, 0),
                new SaveMeaningRequest("vi", MeaningType.Meaning, $"Nghĩa {hanViet}", 1)
            ],
            ExampleWords:
            [
                new SaveExampleWordRequest($"{character}景", kana, $"Ví dụ {hanViet}", $"{character}がきれいです。")
            ]);
    }

    private static async Task<(int Id, string PublishedEtag)> CreateAndPublishKanjiAsync(
        HttpClient client,
        string adminToken,
        string character,
        string hanViet,
        string kana)
    {
        var payload = BuildCompleteKanjiPayload(character, hanViet, kana);

        int id;
        string etag;
        using (var createResp = await client.SendAsync(RenmeiWebApplicationFactory.WithBearer(
                   HttpMethod.Post, "/api/v1/admin/kanji", adminToken, JsonContent.Create(payload))))
        {
            Assert.Equal(HttpStatusCode.Created, createResp.StatusCode);
            etag = createResp.Headers.ETag!.Tag;
            id = (await createResp.Content.ReadFromJsonAsync<KanjiAdminDetailDto>(RenmeiWebApplicationFactory.JsonOptions))!.Id;
        }

        using (var submitResp = await client.SendAsync(RenmeiWebApplicationFactory.WithBearer(
                   HttpMethod.Post, $"/api/v1/admin/kanji/{id}/submit-review", adminToken, ifMatch: etag)))
        {
            Assert.Equal(HttpStatusCode.OK, submitResp.StatusCode);
            etag = submitResp.Headers.ETag!.Tag;
        }

        string publishedEtag;
        using (var pubResp = await client.SendAsync(RenmeiWebApplicationFactory.WithBearer(
                   HttpMethod.Post, $"/api/v1/admin/kanji/{id}/publish", adminToken, ifMatch: etag)))
        {
            Assert.Equal(HttpStatusCode.OK, pubResp.StatusCode);
            publishedEtag = pubResp.Headers.ETag!.Tag;
        }

        return (id, publishedEtag);
    }
}
