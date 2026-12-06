using Microsoft.EntityFrameworkCore;
using Renmei.Domain.Users;
using Renmei.Infrastructure.Auth;
using Renmei.Infrastructure.Persistence;

namespace Renmei.Infrastructure.Tests.Auth;

public sealed class RefreshTokenStoreTests
{
    private static readonly DateTime FixedNow = new(2026, 12, 6, 10, 0, 0, DateTimeKind.Utc);

    private static DbContextOptions<ApplicationDbContext> CreateOptions()
        => new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase($"refresh-store-{Guid.NewGuid()}")
            .Options;

    [Fact]
    [Trait("Requirement", "FR-001")]
    [Trait("Requirement", "NFR-002")]
    public async Task AddAsync_and_FindByHashAsync_persist_token_and_return_untracked_entity()
    {
        var options = CreateOptions();
        var userId = Guid.NewGuid();
        var familyId = Guid.NewGuid();

        await using (var writeDb = new ApplicationDbContext(options))
        {
            var store = new RefreshTokenStore(writeDb);
            var token = new RefreshToken(
                userId,
                "sha256-token-hash-01",
                FixedNow.AddDays(7),
                createdAtUtc: FixedNow,
                tokenFamilyId: familyId,
                createdByIp: "10.0.0.12");

            await store.AddAsync(token, CancellationToken.None);
        }

        await using var readDb = new ApplicationDbContext(options);
        var readStore = new RefreshTokenStore(readDb);

        var found = await readStore.FindByHashAsync("sha256-token-hash-01", CancellationToken.None);
        Assert.NotNull(found);
        Assert.Equal(userId, found.UserId);
        Assert.Equal(familyId, found.TokenFamilyId);
        Assert.Equal("10.0.0.12", found.CreatedByIp);
        Assert.Empty(readDb.ChangeTracker.Entries());

        var missing = await readStore.FindByHashAsync("unknown-hash", CancellationToken.None);
        Assert.Null(missing);
    }

    [Fact]
    [Trait("Requirement", "NFR-002")]
    public async Task TryRevokeAsync_revokes_active_token_once_and_returns_false_for_already_revoked_or_unknown_id()
    {
        var options = CreateOptions();
        Guid tokenId;

        await using (var seedDb = new ApplicationDbContext(options))
        {
            var token = new RefreshToken(Guid.NewGuid(), "hash-active", FixedNow.AddDays(7), FixedNow);
            seedDb.RefreshTokens.Add(token);
            await seedDb.SaveChangesAsync();
            tokenId = token.Id;
        }

        var firstRevokeTime = FixedNow.AddMinutes(5);
        await using (var actDb1 = new ApplicationDbContext(options))
        {
            var store = new RefreshTokenStore(actDb1);
            Assert.False(await store.TryRevokeAsync(Guid.NewGuid(), firstRevokeTime, CancellationToken.None));
            Assert.True(await store.TryRevokeAsync(tokenId, firstRevokeTime, CancellationToken.None));
        }

        // Lần thu hồi thứ hai trả false và bảo toàn dấu thời gian thu hồi đầu tiên
        await using (var actDb2 = new ApplicationDbContext(options))
        {
            var store = new RefreshTokenStore(actDb2);
            Assert.False(await store.TryRevokeAsync(tokenId, firstRevokeTime.AddHours(2), CancellationToken.None));
        }

        await using var verifyDb = new ApplicationDbContext(options);
        var persisted = await verifyDb.RefreshTokens.SingleAsync(t => t.Id == tokenId);
        Assert.Equal(firstRevokeTime, persisted.RevokedAt);
    }

    [Fact]
    [Trait("Requirement", "FR-011")]
    [Trait("Requirement", "NFR-002")]
    public async Task RevokeAllActiveAsync_revokes_only_target_users_active_tokens_and_preserves_prior_revocations()
    {
        var options = CreateOptions();
        var targetUser = Guid.NewGuid();
        var otherUser = Guid.NewGuid();
        var priorRevokedAt = FixedNow.AddMinutes(-30);

        Guid active1Id;
        Guid active2Id;
        Guid alreadyRevokedId;
        Guid otherUserTokenId;

        await using (var seedDb = new ApplicationDbContext(options))
        {
            var active1 = new RefreshToken(targetUser, "hash-u1-a1", FixedNow.AddDays(7), FixedNow.AddHours(-2));
            var active2 = new RefreshToken(targetUser, "hash-u1-a2", FixedNow.AddDays(7), FixedNow.AddHours(-1));
            var alreadyRevoked = new RefreshToken(targetUser, "hash-u1-rev", FixedNow.AddDays(7), FixedNow.AddHours(-3));
            alreadyRevoked.Revoke(priorRevokedAt, reason: "LoggedOut");

            var otherActive = new RefreshToken(otherUser, "hash-u2-a1", FixedNow.AddDays(7), FixedNow);

            seedDb.RefreshTokens.AddRange(active1, active2, alreadyRevoked, otherActive);
            await seedDb.SaveChangesAsync();

            active1Id = active1.Id;
            active2Id = active2.Id;
            alreadyRevokedId = alreadyRevoked.Id;
            otherUserTokenId = otherActive.Id;
        }

        var bulkRevokeAt = FixedNow.AddMinutes(15);
        await using (var actDb = new ApplicationDbContext(options))
        {
            var store = new RefreshTokenStore(actDb);
            var count = await store.RevokeAllActiveAsync(targetUser, bulkRevokeAt, CancellationToken.None);
            Assert.Equal(2, count);

            var zeroWhenRepeated = await store.RevokeAllActiveAsync(targetUser, bulkRevokeAt.AddMinutes(1), CancellationToken.None);
            Assert.Equal(0, zeroWhenRepeated);
        }

        await using var verifyDb = new ApplicationDbContext(options);
        Assert.Equal(bulkRevokeAt, (await verifyDb.RefreshTokens.SingleAsync(t => t.Id == active1Id)).RevokedAt);
        Assert.Equal(bulkRevokeAt, (await verifyDb.RefreshTokens.SingleAsync(t => t.Id == active2Id)).RevokedAt);
        Assert.Equal(priorRevokedAt, (await verifyDb.RefreshTokens.SingleAsync(t => t.Id == alreadyRevokedId)).RevokedAt);
        Assert.Null((await verifyDb.RefreshTokens.SingleAsync(t => t.Id == otherUserTokenId)).RevokedAt);
    }
}
