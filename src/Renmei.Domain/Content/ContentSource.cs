namespace Renmei.Domain.Content;

public class ContentSource
{
    private ContentSource() { }

    public ContentSource(
        string name,
        string license,
        string? licenseUrl = null,
        string? attributionText = null,
        string? url = null,
        DateTime? licenseCheckedAtUtc = null,
        string usage = "general",
        DateTime? createdAtUtc = null)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("Name is required.", nameof(name));
        if (string.IsNullOrWhiteSpace(license)) throw new ArgumentException("License is required.", nameof(license));
        if (string.IsNullOrWhiteSpace(usage)) throw new ArgumentException("Usage is required.", nameof(usage));

        Name = name.Trim();
        Usage = usage.Trim();
        License = license.Trim();
        LicenseUrl = licenseUrl;
        AttributionText = attributionText;
        Url = url;
        LicenseCheckedAt = licenseCheckedAtUtc;
        CreatedAt = createdAtUtc ?? DateTime.UtcNow;
    }

    public int Id { get; private set; }
    public string Name { get; private set; } = null!;
    public string Usage { get; private set; } = "general";
    public string License { get; private set; } = null!;
    public string? LicenseUrl { get; private set; }
    public string? AttributionText { get; private set; }
    public string? Url { get; private set; }
    public DateTime? LicenseCheckedAt { get; private set; }
    public DateTime CreatedAt { get; private set; }
}
