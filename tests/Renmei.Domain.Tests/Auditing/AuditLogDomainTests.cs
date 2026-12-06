using Renmei.Domain.Auditing;

namespace Renmei.Domain.Tests.Auditing;

public sealed class AuditLogDomainTests
{
    private static readonly DateTime FixedNow = new(2026, 12, 6, 10, 0, 0, DateTimeKind.Utc);

    [Theory]
    [Trait("Requirement", "FR-013")]
    [Trait("Requirement", "NFR-004")]
    [InlineData(null, "Kanji", "1")]
    [InlineData("", "Kanji", "1")]
    [InlineData("   ", "Kanji", "1")]
    [InlineData("CREATE_KANJI", null, "1")]
    [InlineData("CREATE_KANJI", "", "1")]
    [InlineData("CREATE_KANJI", "   ", "1")]
    [InlineData("CREATE_KANJI", "Kanji", null)]
    [InlineData("CREATE_KANJI", "Kanji", "")]
    [InlineData("CREATE_KANJI", "Kanji", "   ")]
    public void Constructor_throws_ArgumentException_when_required_fields_are_missing(
        string? action,
        string? entityType,
        string? entityId)
    {
        Assert.Throws<ArgumentException>(() =>
            new AuditLog(Guid.NewGuid(), action!, entityType!, entityId!, null, "127.0.0.1", FixedNow));
    }

    [Fact]
    [Trait("Requirement", "FR-013")]
    [Trait("Requirement", "NFR-004")]
    public void Constructor_trims_identifiers_preserves_optional_fields_and_normalizes_ip_boundaries()
    {
        var actorId = Guid.NewGuid();
        // Chuỗi IPv6 tối đa chuẩn 45 ký tự (IPv4-mapped IPv6)
        const string exact45CharIp = "0000:0000:0000:0000:0000:ffff:192.168.100.228";
        Assert.Equal(45, exact45CharIp.Length);

        var exactIpLog = new AuditLog(
            actorId,
            "  LOCK_USER  ",
            "  User  ",
            $"  {actorId}  ",
            "{\"reason\":\"violation\"}",
            $"  {exact45CharIp}  ",
            FixedNow);

        Assert.Equal(actorId, exactIpLog.ActorUserId);
        Assert.Equal("LOCK_USER", exactIpLog.Action);
        Assert.Equal("User", exactIpLog.EntityType);
        Assert.Equal(actorId.ToString(), exactIpLog.EntityId);
        Assert.Equal("{\"reason\":\"violation\"}", exactIpLog.DetailsJson);
        Assert.Equal(exact45CharIp, exactIpLog.IpAddress);
        Assert.Equal(FixedNow, exactIpLog.CreatedAt);

        var blankIpLog = new AuditLog(null, "SEED_ADMIN", "User", "sys", null, "   ", FixedNow);
        Assert.Null(blankIpLog.ActorUserId);
        Assert.Null(blankIpLog.DetailsJson);
        Assert.Null(blankIpLog.IpAddress);

        var oversizedIp = new string('f', 60);
        var truncatedIpLog = new AuditLog(actorId, "UNLOCK_USER", "User", "1", null, oversizedIp, FixedNow);
        Assert.NotNull(truncatedIpLog.IpAddress);
        Assert.Equal(45, truncatedIpLog.IpAddress.Length);
    }
}
