namespace Renmei.Domain.Content;

public class KanjiRevision
{
    private KanjiRevision() { }

    public KanjiRevision(
        int kanjiId,
        int version,
        string contentJson,
        Guid? createdBy,
        DateTime createdAtUtc)
    {
        if (version < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(version), "Version must be at least 1.");
        }

        if (string.IsNullOrWhiteSpace(contentJson))
        {
            throw new ArgumentException("ContentJson is required.", nameof(contentJson));
        }

        Id = Guid.NewGuid();
        KanjiId = kanjiId;
        Version = version;
        ContentJson = contentJson;
        CreatedBy = createdBy;
        CreatedAt = createdAtUtc;
    }

    public Guid Id { get; private set; }
    public int KanjiId { get; private set; }
    public int Version { get; private set; }
    public string ContentJson { get; private set; } = null!;
    public Guid? CreatedBy { get; private set; }
    public DateTime CreatedAt { get; private set; }
}
