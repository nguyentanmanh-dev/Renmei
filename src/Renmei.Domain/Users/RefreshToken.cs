namespace Renmei.Domain.Users;

public class RefreshToken
{
    private RefreshToken() { }

    public RefreshToken(
        Guid userId,
        string tokenHash,
        DateTime expiresAtUtc,
        DateTime? createdAtUtc = null,
        Guid? tokenFamilyId = null,
        string? createdByIp = null,
        string? deviceInfo = null)
    {
        if (string.IsNullOrWhiteSpace(tokenHash)) throw new ArgumentException("TokenHash is required.", nameof(tokenHash));

        Id = Guid.NewGuid();
        UserId = userId;
        TokenHash = tokenHash;
        TokenFamilyId = tokenFamilyId ?? Guid.NewGuid();
        ExpiresAt = expiresAtUtc;
        CreatedAt = createdAtUtc ?? DateTime.UtcNow;
        CreatedByIp = createdByIp;
        DeviceInfo = deviceInfo;
    }

    public Guid Id { get; private set; }
    public Guid UserId { get; private set; }
    public string TokenHash { get; private set; } = null!;
    public Guid TokenFamilyId { get; private set; }
    public string? ReplacedByTokenHash { get; private set; }
    public DateTime ExpiresAt { get; private set; }
    public DateTime? RevokedAt { get; private set; }
    public string? RevokedReason { get; private set; }
    public string? CreatedByIp { get; private set; }
    public string? RevokedByIp { get; private set; }
    public string? DeviceInfo { get; private set; }
    public DateTime CreatedAt { get; private set; }

    public bool IsActive(DateTime nowUtc) => RevokedAt is null && ExpiresAt > nowUtc;

    public void Revoke(DateTime nowUtc, string? reason = null, string? byIp = null, string? replacedByTokenHash = null)
    {
        if (RevokedAt is not null)
        {
            return;
        }

        RevokedAt = nowUtc;
        RevokedReason = reason;
        RevokedByIp = byIp;
        ReplacedByTokenHash = replacedByTokenHash;
    }
}
