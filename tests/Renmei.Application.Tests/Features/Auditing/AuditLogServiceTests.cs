using Microsoft.EntityFrameworkCore;
using Renmei.Application.Features.Auditing;
using Renmei.Application.Tests.Support;
using Renmei.Domain.Auditing;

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
}
