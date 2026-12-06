using Renmei.Domain.Enums;
using Renmei.Domain.Users;

namespace Renmei.Domain.Tests.Users;

public sealed class TokenDomainTests
{
    private static readonly DateTime FixedNow = new(2026, 12, 6, 10, 0, 0, DateTimeKind.Utc);

    [Theory]
    [Trait("Requirement", "NFR-002")]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void RefreshToken_constructor_throws_when_tokenHash_is_null_or_whitespace(string? badHash)
    {
        Assert.Throws<ArgumentException>(() =>
            new RefreshToken(Guid.NewGuid(), badHash!, FixedNow.AddDays(7), FixedNow));
    }

    [Fact]
    [Trait("Requirement", "FR-001")]
    [Trait("Requirement", "NFR-002")]
    public void RefreshToken_initializes_family_and_metadata_and_evaluates_IsActive_boundaries()
    {
        var userId = Guid.NewGuid();
        var explicitFamilyId = Guid.NewGuid();
        var expiresAt = FixedNow.AddDays(7);

        var autoFamily = new RefreshToken(userId, "sha256-hash-1", expiresAt, FixedNow);
        Assert.NotEqual(Guid.Empty, autoFamily.Id);
        Assert.NotEqual(Guid.Empty, autoFamily.TokenFamilyId);
        Assert.Equal(FixedNow, autoFamily.CreatedAt);
        Assert.Null(autoFamily.CreatedByIp);
        Assert.Null(autoFamily.DeviceInfo);

        var explicitToken = new RefreshToken(
            userId,
            "sha256-hash-2",
            expiresAt,
            createdAtUtc: FixedNow,
            tokenFamilyId: explicitFamilyId,
            createdByIp: "10.0.0.8",
            deviceInfo: "Renmei.Maui/1.0 Android 14");

        Assert.Equal(explicitFamilyId, explicitToken.TokenFamilyId);
        Assert.Equal("10.0.0.8", explicitToken.CreatedByIp);
        Assert.Equal("Renmei.Maui/1.0 Android 14", explicitToken.DeviceInfo);

        // Trước hạn -> Active; đúng mốc ExpiresAt hoặc sau hạn -> không còn Active
        Assert.True(explicitToken.IsActive(expiresAt.AddTicks(-1)));
        Assert.False(explicitToken.IsActive(expiresAt));
        Assert.False(explicitToken.IsActive(expiresAt.AddSeconds(1)));
    }

    [Fact]
    [Trait("Requirement", "NFR-002")]
    public void RefreshToken_Revoke_records_metadata_once_and_is_idempotent()
    {
        var token = new RefreshToken(Guid.NewGuid(), "sha256-hash", FixedNow.AddDays(7), FixedNow);
        var revokedAt = FixedNow.AddMinutes(10);

        token.Revoke(revokedAt, reason: "Rotated", byIp: "10.0.0.1", replacedByTokenHash: "new-sha256-hash");

        Assert.False(token.IsActive(FixedNow.AddMinutes(11)));
        Assert.Equal(revokedAt, token.RevokedAt);
        Assert.Equal("Rotated", token.RevokedReason);
        Assert.Equal("10.0.0.1", token.RevokedByIp);
        Assert.Equal("new-sha256-hash", token.ReplacedByTokenHash);

        // Gọi Revoke lần 2 không được ghi đè dấu thời gian hoặc nguyên nhân thu hồi ban đầu
        token.Revoke(revokedAt.AddHours(1), reason: "OverwriteAttempt", byIp: "192.168.1.9", replacedByTokenHash: "other-hash");

        Assert.Equal(revokedAt, token.RevokedAt);
        Assert.Equal("Rotated", token.RevokedReason);
        Assert.Equal("10.0.0.1", token.RevokedByIp);
        Assert.Equal("new-sha256-hash", token.ReplacedByTokenHash);
    }

    [Theory]
    [Trait("Requirement", "NFR-002")]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void UserToken_constructor_throws_when_tokenHash_is_null_or_whitespace(string? badHash)
    {
        Assert.Throws<ArgumentException>(() =>
            new UserToken(Guid.NewGuid(), TokenPurpose.VerifyEmail, badHash!, FixedNow.AddHours(24)));
    }

    [Theory]
    [Trait("Requirement", "NFR-002")]
    [InlineData(TokenPurpose.VerifyEmail)]
    [InlineData(TokenPurpose.ResetPassword)]
    public void UserToken_constructor_sets_properties_with_null_UsedAt(TokenPurpose purpose)
    {
        var userId = Guid.NewGuid();
        var expires = FixedNow.AddHours(1);

        var token = new UserToken(userId, purpose, "hashed-one-time-token", expires);

        Assert.NotEqual(Guid.Empty, token.Id);
        Assert.Equal(userId, token.UserId);
        Assert.Equal(purpose, token.Purpose);
        Assert.Equal("hashed-one-time-token", token.TokenHash);
        Assert.Equal(expires, token.ExpiresAt);
        Assert.Null(token.UsedAt);
    }
}
