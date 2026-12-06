using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Renmei.Application.Abstractions;
using Renmei.Application.Features.Auditing;
using Renmei.Application.Features.Auth;
using Renmei.Application.Features.KanjiAdmin;
using Renmei.Application.Features.UserAdmin;
using Renmei.Application.Tests.Support;
using Renmei.Domain.Auditing;
using Renmei.Domain.Content;
using Renmei.Domain.Enums;
using Renmei.Domain.Users;
using Renmei.Infrastructure.Auth;

namespace Renmei.Application.Tests.Features.Auditing;

public sealed class AuditLogServiceTests
{
    private static readonly DateTime BaseTime = new(2026, 12, 3, 8, 0, 0, DateTimeKind.Utc);

    [Fact]
    [Trait("Requirement", "FR-013")]
    public void AuditLog_constructor_trims_fields_and_bounds_oversized_ip_address()
    {
        var longIp = "fe80:0000:0000:0000:0202:b3ff:fe1e:8329%ethernet_interface_99";
        var log = new AuditLog(
            Guid.NewGuid(),
            "  UPDATE_KANJI  ",
            "  Kanji ",
            " 42 ",
            "{\"version\":2}",
            longIp,
            BaseTime);

        Assert.Equal("UPDATE_KANJI", log.Action);
        Assert.Equal("Kanji", log.EntityType);
        Assert.Equal("42", log.EntityId);
        Assert.NotNull(log.IpAddress);
        Assert.Equal(45, log.IpAddress.Length);
    }

    [Fact]
    [Trait("Requirement", "FR-013")]
    public async Task ListAsync_orders_newest_first_by_CreatedAt_then_Id_and_paginates_without_duplicates()
    {
        var db = new TestDb();
        var actor = Guid.NewGuid();

        await using (var seed = db.NewContext())
        {
            seed.AuditLogs.AddRange(
                new AuditLog(actor, "CREATE_KANJI", "Kanji", "1", "{\"char\":\"一\"}", "10.0.0.1", BaseTime),
                new AuditLog(actor, "SUBMIT_REVIEW_KANJI", "Kanji", "1", null, "10.0.0.1", BaseTime.AddMinutes(1)),
                new AuditLog(actor, "PUBLISH_KANJI", "Kanji", "1", null, "10.0.0.1", BaseTime.AddMinutes(2)));
            await seed.SaveChangesAsync();
        }

        await using var ctx = db.NewContext();
        var sut = new AuditLogQueryService(ctx);

        var page1 = await sut.ListAsync(new ListAuditLogsRequest { Page = 1, PageSize = 2 }, CancellationToken.None);
        var page2 = await sut.ListAsync(new ListAuditLogsRequest { Page = 2, PageSize = 2 }, CancellationToken.None);

        Assert.Equal(3, page1.TotalItems);
        Assert.Equal(2, page1.TotalPages);
        Assert.Equal(["PUBLISH_KANJI", "SUBMIT_REVIEW_KANJI"], page1.Items.Select(i => i.Action));
        Assert.Equal(["CREATE_KANJI"], page2.Items.Select(i => i.Action));
    }

    [Fact]
    [Trait("Requirement", "FR-013")]
    public async Task ListAsync_filters_by_actorUserId_and_entityType()
    {
        var db = new TestDb();
        var adminA = Guid.NewGuid();
        var editorB = Guid.NewGuid();

        await using (var seed = db.NewContext())
        {
            seed.AuditLogs.AddRange(
                new AuditLog(editorB, "CREATE_KANJI", "Kanji", "10", null, "10.0.0.2", BaseTime),
                new AuditLog(editorB, "UPDATE_KANJI", "Kanji", "10", null, "10.0.0.2", BaseTime.AddMinutes(1)),
                new AuditLog(adminA, "LOCK_USER", "User", Guid.NewGuid().ToString(), null, "10.0.0.1", BaseTime.AddMinutes(2)),
                new AuditLog(adminA, "PUBLISH_KANJI", "Kanji", "10", null, "10.0.0.1", BaseTime.AddMinutes(3)));
            await seed.SaveChangesAsync();
        }

        await using var ctx = db.NewContext();
        var sut = new AuditLogQueryService(ctx);

        var byActor = await sut.ListAsync(
            new ListAuditLogsRequest { ActorUserId = adminA },
            CancellationToken.None);
        Assert.Equal(2, byActor.TotalItems);
        Assert.Equal(["PUBLISH_KANJI", "LOCK_USER"], byActor.Items.Select(x => x.Action));

        var byEntity = await sut.ListAsync(
            new ListAuditLogsRequest { EntityType = "  User  " },
            CancellationToken.None);
        var singleUserAudit = Assert.Single(byEntity.Items);
        Assert.Equal("LOCK_USER", singleUserAudit.Action);
        Assert.Equal(adminA, singleUserAudit.ActorUserId);

        var combined = await sut.ListAsync(
            new ListAuditLogsRequest { ActorUserId = adminA, EntityType = "Kanji" },
            CancellationToken.None);
        var singleCombined = Assert.Single(combined.Items);
        Assert.Equal("PUBLISH_KANJI", singleCombined.Action);
    }

    [Fact]
    [Trait("Requirement", "FR-013")]
    [Trait("Requirement", "NFR-004")]
    public async Task ApplicationDbContext_enforces_append_only_AuditLogs_rejecting_update_and_delete()
    {
        var db = new TestDb();
        long savedId;

        await using (var seed = db.NewContext())
        {
            var entry = new AuditLog(Guid.NewGuid(), "LOCK_USER", "User", "u-1", "{\"newStatus\":\"Locked\"}", "127.0.0.1", BaseTime);
            seed.AuditLogs.Add(entry);
            await seed.SaveChangesAsync();
            savedId = entry.Id;
        }

        // Cố tình đánh dấu sửa (Modified) -> ném InvalidOperationException ở cả SaveChangesAsync và SaveChanges
        await using (var modifyCtx = db.NewContext())
        {
            var tracked = await modifyCtx.AuditLogs.SingleAsync(a => a.Id == savedId);
            modifyCtx.MarkAsModified(tracked);

            await Assert.ThrowsAsync<InvalidOperationException>(() => modifyCtx.SaveChangesAsync());
            Assert.Throws<InvalidOperationException>(() => modifyCtx.SaveChanges());
        }

        // Cố tình xóa (Deleted) -> ném InvalidOperationException
        await using (var deleteCtx = db.NewContext())
        {
            var tracked = await deleteCtx.AuditLogs.SingleAsync(a => a.Id == savedId);
            deleteCtx.AuditLogs.Remove(tracked);

            await Assert.ThrowsAsync<InvalidOperationException>(() => deleteCtx.SaveChangesAsync());
            Assert.Throws<InvalidOperationException>(() => deleteCtx.SaveChanges());
        }

        // Dữ liệu gốc trong bảng vẫn còn nguyên vẹn
        await using var verifyCtx = db.NewContext();
        var intact = await verifyCtx.AuditLogs.SingleAsync(a => a.Id == savedId);
        Assert.Equal("LOCK_USER", intact.Action);
        Assert.Equal("{\"newStatus\":\"Locked\"}", intact.DetailsJson);
    }

    private sealed class CustomCurrentUser(Guid? userId, string? ipAddress) : ICurrentUser
    {
        public Guid? UserId => userId;
        public string? IpAddress => ipAddress;
    }

    [Fact]
    [Trait("Requirement", "FR-013")]
    [Trait("Requirement", "NFR-004")]
    public async Task AuditLogRecorder_Stage_validates_arguments_resolves_actor_precedence_and_serializes_unicode_and_enums()
    {
        var db = new TestDb();
        await using var ctx = db.NewContext();

        Assert.Throws<ArgumentNullException>(() =>
            AuditLogRecorder.Stage(null!, new StubCurrentUser(), "CREATE_KANJI", "Kanji", "1", null, BaseTime));
        Assert.Throws<ArgumentNullException>(() =>
            AuditLogRecorder.Stage(ctx, null!, "CREATE_KANJI", "Kanji", "1", null, BaseTime));

        var ambientActor = Guid.NewGuid();
        var explicitActor = Guid.NewGuid();

        AuditLogRecorder.Stage(
            ctx,
            new CustomCurrentUser(ambientActor, "10.10.0.1"),
            "UPDATE_KANJI",
            "Kanji",
            "88",
            new { Character = "日", Status = KanjiStatus.Published, NoteVi = "Đã kiểm duyệt" },
            BaseTime,
            explicitActorUserId: explicitActor);

        AuditLogRecorder.Stage(
            ctx,
            new CustomCurrentUser(ambientActor, null),
            "ARCHIVE_KANJI",
            "Kanji",
            "89",
            details: null,
            BaseTime.AddSeconds(1));

        AuditLogRecorder.Stage(
            ctx,
            new CustomCurrentUser(null, "127.0.0.1"),
            "SYSTEM_CLEANUP",
            "RefreshToken",
            "batch-1",
            new { Purged = 5 },
            BaseTime.AddSeconds(2));

        await ctx.SaveChangesAsync();

        await using var verifyCtx = db.NewContext();
        var logs = await verifyCtx.AuditLogs.OrderBy(a => a.Id).ToListAsync();
        Assert.Equal(3, logs.Count);

        Assert.Equal(explicitActor, logs[0].ActorUserId);
        Assert.Equal("10.10.0.1", logs[0].IpAddress);
        Assert.NotNull(logs[0].DetailsJson);
        Assert.Contains("\"character\":\"日\"", logs[0].DetailsJson, StringComparison.Ordinal);
        Assert.Contains("\"status\":\"Published\"", logs[0].DetailsJson, StringComparison.Ordinal);
        Assert.Contains("\"noteVi\":\"Đã kiểm duyệt\"", logs[0].DetailsJson, StringComparison.Ordinal);

        Assert.Equal(ambientActor, logs[1].ActorUserId);
        Assert.Null(logs[1].DetailsJson);
        Assert.Null(logs[1].IpAddress);

        Assert.Null(logs[2].ActorUserId);
    }

    [Fact]
    [Trait("Requirement", "FR-013")]
    public async Task ListAsync_breaks_CreatedAt_ties_by_Id_descending_handles_out_of_range_page_and_uses_AsNoTracking()
    {
        var db = new TestDb();
        var actor = Guid.NewGuid();

        await using (var seed = db.NewContext())
        {
            seed.AuditLogs.AddRange(
                new AuditLog(actor, "STEP_1", "Kanji", "1", null, "10.0.0.1", BaseTime),
                new AuditLog(actor, "STEP_2", "Kanji", "1", null, "10.0.0.1", BaseTime),
                new AuditLog(actor, "STEP_3", "Kanji", "1", null, "10.0.0.1", BaseTime));
            await seed.SaveChangesAsync();
        }

        await using var ctx = db.NewContext();
        var sut = new AuditLogQueryService(ctx);

        await Assert.ThrowsAsync<ArgumentNullException>(() => sut.ListAsync(null!, CancellationToken.None));

        var tiedPage = await sut.ListAsync(new ListAuditLogsRequest { Page = 1, PageSize = 10 }, CancellationToken.None);
        Assert.Equal(["STEP_3", "STEP_2", "STEP_1"], tiedPage.Items.Select(x => x.Action));
        Assert.Empty(ctx.ChangeTracker.Entries());

        var outOfRange = await sut.ListAsync(new ListAuditLogsRequest { Page = 5, PageSize = 2 }, CancellationToken.None);
        Assert.Empty(outOfRange.Items);
        Assert.Equal(3, outOfRange.TotalItems);
        Assert.Equal(2, outOfRange.TotalPages);
    }

    [Fact]
    [Trait("Requirement", "FR-013")]
    [Trait("Requirement", "NFR-004")]
    public async Task Failed_admin_mutations_in_User_and_Kanji_services_never_record_AuditLogs()
    {
        var db = new TestDb();
        User admin;
        User deletedUser;
        int draftEmptyKanjiId;

        await using (var seed = db.NewContext())
        {
            await seed.Database.EnsureCreatedAsync();

            admin = new User("admin@renmei.vn", "hash", "Admin", BaseTime, emailConfirmed: true);
            admin.AddRole(RoleIds.Admin);

            deletedUser = new User("deleted@renmei.vn", "hash", "Deleted", BaseTime, emailConfirmed: false);
            deletedUser.AddRole(RoleIds.User);
            deletedUser.SoftDelete(deletedUser.Id, BaseTime);

            var source = new ContentSource(AdminKanjiService.DefaultSourceName, "CC-BY-4.0", null, "Renmei");
            seed.ContentSources.Add(source);
            seed.Users.AddRange(admin, deletedUser);
            await seed.SaveChangesAsync();

            var draftKanji = new Domain.Content.Kanji("月", 5, source.Id, admin.Id, BaseTime);
            seed.Kanji.Add(draftKanji);
            await seed.SaveChangesAsync();
            draftEmptyKanjiId = draftKanji.Id;
        }

        await using (var actCtx = db.NewContext())
        {
            // 1. Thất bại trên AdminUserService: thiếu actor, không tìm thấy user, tự khóa, user đã xóa
            var unauthUserSvc = new AdminUserService(actCtx, new RefreshTokenStore(actCtx), new CustomCurrentUser(null, "127.0.0.1"));
            Assert.Equal(AdminUserError.ActorRequired, (await unauthUserSvc.UpdateStatusAsync(deletedUser.Id, new UpdateUserStatusRequest(UserStatus.Locked), CancellationToken.None)).Error);

            var adminUserSvc = new AdminUserService(actCtx, new RefreshTokenStore(actCtx), new CustomCurrentUser(admin.Id, "127.0.0.1"));
            Assert.Equal(AdminUserError.NotFound, (await adminUserSvc.UpdateStatusAsync(Guid.NewGuid(), new UpdateUserStatusRequest(UserStatus.Locked), CancellationToken.None)).Error);
            Assert.Equal(AdminUserError.SelfLockForbidden, (await adminUserSvc.UpdateStatusAsync(admin.Id, new UpdateUserStatusRequest(UserStatus.Locked), CancellationToken.None)).Error);
            Assert.Equal(AdminUserError.UserDeleted, (await adminUserSvc.UpdateStatusAsync(deletedUser.Id, new UpdateUserStatusRequest(UserStatus.Locked), CancellationToken.None)).Error);
            Assert.Equal(AdminUserError.UserDeleted, (await adminUserSvc.UpdateRolesAsync(deletedUser.Id, new UpdateUserRolesRequest([RoleIds.Editor]), CancellationToken.None)).Error);

            // 2. Thất bại trên AdminKanjiService: trùng chữ, sai đầu vào, không tìm thấy, sai trạng thái hoặc thiếu nội dung khi duyệt/publish
            var kanjiSvc = new AdminKanjiService(actCtx, new CustomCurrentUser(admin.Id, "127.0.0.1"));
            var dupReq = new SaveKanjiRequest("月", 5, 4, "月", null, null, null, null, null, null, null, null);
            Assert.Equal(KanjiError.Duplicate, (await kanjiSvc.CreateAsync(dupReq, CancellationToken.None)).Error);

            var badSourceReq = new SaveKanjiRequest("火", 5, 4, "火", null, null, null, null, SourceId: 99999, null, null, null);
            Assert.Equal(KanjiError.SourceMissing, (await kanjiSvc.CreateAsync(badSourceReq, CancellationToken.None)).Error);

            var detail = (await kanjiSvc.GetDetailAsync(draftEmptyKanjiId, CancellationToken.None))!;
            Assert.Equal(KanjiError.IncompleteContent, (await kanjiSvc.SubmitReviewAsync(draftEmptyKanjiId, detail.RowVersion, CancellationToken.None)).Error);
            Assert.Equal(KanjiError.InvalidStatusTransition, (await kanjiSvc.PublishAsync(draftEmptyKanjiId, detail.RowVersion, CancellationToken.None)).Error);
            Assert.Equal(KanjiError.NotFound, (await kanjiSvc.ArchiveAsync(99999, [1, 2, 3, 4, 5, 6, 7, 8], CancellationToken.None)).Error);
        }

        await using var verifyCtx = db.NewContext();
        Assert.Equal(0, await verifyCtx.AuditLogs.CountAsync());
    }
}
