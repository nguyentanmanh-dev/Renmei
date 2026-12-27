using Microsoft.EntityFrameworkCore;
using Renmei.Domain.Content;
using Renmei.Infrastructure.Persistence;

namespace Renmei.Infrastructure.Tests.Persistence;

public sealed class KanjiRevisionPersistenceTests
{
    private static ApplicationDbContext CreateInMemoryDb(string name)
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(name)
            .Options;
        return new ApplicationDbContext(options);
    }

    [Fact]
    [Trait("Requirement", "FR-010")]
    public async Task KanjiRevision_normalizes_CreatedAt_to_UTC_and_ApplicationDbContext_enforces_append_only_immutability()
    {
        var dbName = $"kanji-rev-append-only-{Guid.NewGuid():N}";
        var localTime = new DateTime(2026, 12, 27, 10, 30, 0, DateTimeKind.Unspecified);

        Guid revisionId;
        await using (var seed = CreateInMemoryDb(dbName))
        {
            var rev = new KanjiRevision(
                kanjiId: 42,
                version: 1,
                contentJson: "{\"id\":42,\"character\":\"日\",\"jlptLevel\":5,\"version\":1}",
                createdBy: null,
                createdAtUtc: localTime);

            Assert.Equal(DateTimeKind.Utc, rev.CreatedAt.Kind);
            seed.KanjiRevisions.Add(rev);
            await seed.SaveChangesAsync();
            revisionId = rev.Id;
        }

        // Thử sửa bản ghi KanjiRevision -> bị chặn bởi EnforceAppendOnlyEntities
        await using (var modifyCtx = CreateInMemoryDb(dbName))
        {
            var loaded = await modifyCtx.KanjiRevisions.SingleAsync(r => r.Id == revisionId);
            modifyCtx.Entry(loaded).State = EntityState.Modified;
            await Assert.ThrowsAsync<InvalidOperationException>(() => modifyCtx.SaveChangesAsync());
        }

        // Thử xóa bản ghi KanjiRevision -> bị chặn bởi EnforceAppendOnlyEntities
        await using (var deleteCtx = CreateInMemoryDb(dbName))
        {
            var loaded = await deleteCtx.KanjiRevisions.SingleAsync(r => r.Id == revisionId);
            deleteCtx.KanjiRevisions.Remove(loaded);
            await Assert.ThrowsAsync<InvalidOperationException>(() => deleteCtx.SaveChangesAsync());
        }

        // Domain validation guards
        Assert.Throws<ArgumentOutOfRangeException>(() => new KanjiRevision(0, 1, "{}", null, DateTime.UtcNow));
        Assert.Throws<ArgumentOutOfRangeException>(() => new KanjiRevision(1, 0, "{}", null, DateTime.UtcNow));
        Assert.Throws<ArgumentException>(() => new KanjiRevision(1, 1, "   ", null, DateTime.UtcNow));
    }
}
