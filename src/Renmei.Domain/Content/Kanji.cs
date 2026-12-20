using Renmei.Domain.Enums;
using Renmei.Domain.Exceptions;
using Renmei.Domain.Learning;

namespace Renmei.Domain.Content;

public class Kanji
{
    private readonly List<KanjiReading> _readings = [];
    private readonly List<KanjiMeaning> _meanings = [];
    private readonly List<ExampleWord> _exampleWords = [];

    private Kanji() { }

    public Kanji(string character, int jlptLevel, int sourceId, Guid? createdBy, DateTime nowUtc)
    {
        if (string.IsNullOrWhiteSpace(character)) throw new ArgumentException("Character is required.", nameof(character));
        if (jlptLevel is < 1 or > 5) throw new ArgumentOutOfRangeException(nameof(jlptLevel));

        Character = character;
        JlptLevel = jlptLevel;
        SourceId = sourceId;
        CreatedBy = createdBy;
        UpdatedBy = createdBy;
        CreatedAt = StudyDateResolver.NormalizeToUtc(nowUtc);
        Version = 1;
        Status = KanjiStatus.Draft;
    }

    public int Id { get; private set; }
    public string Character { get; private set; } = null!;
    public int JlptLevel { get; private set; }
    public int? StrokeCount { get; private set; }
    public string? Radical { get; private set; }
    public string? MnemonicVi { get; private set; }
    public string? MnemonicImageUrl { get; private set; }
    public string? StrokeOrderAnimationUrl { get; private set; }
    public string? AudioUrl { get; private set; }
    public KanjiStatus Status { get; private set; }
    public int Version { get; private set; } = 1;
    public int SourceId { get; private set; }
    public string? SourceRef { get; private set; }
    public Guid? ImportBatchId { get; private set; }
    public Guid? CreatedBy { get; private set; }
    public Guid? UpdatedBy { get; private set; }
    public Guid? ReviewedBy { get; private set; }
    public DateTime CreatedAt { get; private set; }
    public DateTime? UpdatedAt { get; private set; }
    public DateTime? ReviewedAt { get; private set; }
    public DateTime? PublishedAt { get; private set; }
    public byte[] RowVersion { get; private set; } = [];

    public IReadOnlyCollection<KanjiReading> Readings => _readings;
    public IReadOnlyCollection<KanjiMeaning> Meanings => _meanings;
    public IReadOnlyCollection<ExampleWord> ExampleWords => _exampleWords;

    public bool IsEditable => Status is KanjiStatus.Draft or KanjiStatus.InReview or KanjiStatus.Published;

    public bool HasCompleteMedia
        => !string.IsNullOrWhiteSpace(MnemonicImageUrl)
           && !string.IsNullOrWhiteSpace(StrokeOrderAnimationUrl)
           && !string.IsNullOrWhiteSpace(AudioUrl);

    public bool IsReadyForPublish => GetMissingPublishRequirements().Count == 0;

    public IReadOnlyList<string> GetMissingReviewRequirements()
        => KanjiPublishPolicy.GetMissingReviewRequirements(_readings, _meanings);

    public IReadOnlyList<string> GetMissingPublishRequirements()
        => KanjiPublishPolicy.GetMissingPublishRequirements(
            MnemonicImageUrl,
            StrokeOrderAnimationUrl,
            AudioUrl,
            _readings,
            _meanings);

    public void UpdateContent(
        int jlptLevel,
        int? strokeCount,
        string? radical,
        string? mnemonicVi,
        string? imageUrl,
        string? animationUrl,
        string? audioUrl,
        int sourceId,
        Guid? by,
        DateTime? nowUtc = null)
    {
        if (!IsEditable)
        {
            throw new DomainException("kanji-not-editable", $"Kanji in status {Status} cannot be edited.");
        }

        if (jlptLevel is < 1 or > 5)
        {
            throw new ArgumentOutOfRangeException(nameof(jlptLevel));
        }

        JlptLevel = jlptLevel;
        StrokeCount = strokeCount;
        Radical = radical;
        MnemonicVi = mnemonicVi;
        MnemonicImageUrl = imageUrl;
        StrokeOrderAnimationUrl = animationUrl;
        AudioUrl = audioUrl;
        SourceId = sourceId;
        UpdatedBy = by;
        UpdatedAt = StudyDateResolver.NormalizeToUtc(nowUtc ?? DateTime.UtcNow);

        if (Status == KanjiStatus.Published)
        {
            Version++;
        }
    }

    public void ReplaceReadings(IEnumerable<KanjiReading> items)
    {
        _readings.Clear();
        _readings.AddRange(items);
    }

    public void ReplaceMeanings(IEnumerable<KanjiMeaning> items)
    {
        _meanings.Clear();
        _meanings.AddRange(items);
    }

    public void ReplaceExampleWords(IEnumerable<ExampleWord> items)
    {
        _exampleWords.Clear();
        _exampleWords.AddRange(items);
    }

    public void SubmitForReview(Guid? by, DateTime nowUtc)
    {
        if (Status != KanjiStatus.Draft)
        {
            throw new DomainException(
                "kanji-invalid-status-transition",
                $"Kanji in status {Status} cannot be submitted for review; must be Draft.");
        }

        EnsureReadyForReview();

        var normalizedUtc = StudyDateResolver.NormalizeToUtc(nowUtc);
        Status = KanjiStatus.InReview;
        UpdatedBy = by;
        UpdatedAt = normalizedUtc;
    }

    public void ReturnToDraft(Guid? by, DateTime nowUtc)
    {
        if (Status != KanjiStatus.InReview)
        {
            throw new DomainException(
                "kanji-invalid-status-transition",
                $"Kanji in status {Status} cannot be returned to Draft; must be InReview.");
        }

        var normalizedUtc = StudyDateResolver.NormalizeToUtc(nowUtc);
        Status = KanjiStatus.Draft;
        ReviewedBy = by;
        ReviewedAt = normalizedUtc;
        UpdatedBy = by;
        UpdatedAt = normalizedUtc;
    }

    public void Publish(Guid? by, DateTime nowUtc)
    {
        if (Status != KanjiStatus.InReview)
        {
            throw new DomainException(
                "kanji-invalid-status-transition",
                $"Kanji in status {Status} cannot be published; must be InReview.");
        }

        EnsureReadyForPublish();

        var normalizedUtc = StudyDateResolver.NormalizeToUtc(nowUtc);
        Status = KanjiStatus.Published;
        ReviewedBy = by;
        ReviewedAt = normalizedUtc;
        PublishedAt = normalizedUtc;
        UpdatedBy = by;
        UpdatedAt = normalizedUtc;
    }

    public void Archive(Guid? by, DateTime? nowUtc = null)
    {
        if (Status == KanjiStatus.Archived)
        {
            return;
        }

        Status = KanjiStatus.Archived;
        UpdatedBy = by;
        UpdatedAt = StudyDateResolver.NormalizeToUtc(nowUtc ?? DateTime.UtcNow);
    }

    public void EnsureReadyForReview()
    {
        var missing = GetMissingReviewRequirements();
        if (missing.Count > 0)
        {
            throw new DomainException(
                "kanji-incomplete-content",
                $"Kanji cannot be submitted for review because required content is missing or invalid: {string.Join(", ", missing)}.");
        }
    }

    public void EnsureReadyForPublish()
    {
        var missing = GetMissingPublishRequirements();
        if (missing.Count > 0)
        {
            throw new DomainException(
                "kanji-incomplete-content",
                $"Kanji cannot be published because required FR-005 media or phonetic fields are missing or invalid: {string.Join(", ", missing)}. Kanji missing media must remain in Draft or InReview.");
        }
    }
}
