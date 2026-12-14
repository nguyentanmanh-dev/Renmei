using Renmei.Domain.Exceptions;

namespace Renmei.Domain.Placement;

public class PlacementQuestion
{
    public const int MinJlptLevel = 1;
    public const int MaxJlptLevel = 5;

    private readonly List<PlacementOption> _options = [];

    private PlacementQuestion() { }

    public PlacementQuestion(
        string content,
        int jlptLevel,
        int? kanjiId = null,
        bool isActive = true)
    {
        UpdateContent(content, jlptLevel, kanjiId);
        IsActive = isActive;
    }

    public PlacementQuestion(
        string content,
        int jlptLevel,
        IEnumerable<(string OptionText, bool IsCorrect)> options,
        int? kanjiId = null,
        bool isActive = true)
        : this(content, jlptLevel, kanjiId, isActive)
    {
        ReplaceOptions(options);
    }

    public int Id { get; private set; }
    public int? KanjiId { get; private set; }
    public string Content { get; private set; } = null!;
    public int JlptLevel { get; private set; }
    public bool IsActive { get; private set; }

    public IReadOnlyCollection<PlacementOption> Options => _options;

    public void UpdateContent(string content, int jlptLevel, int? kanjiId = null)
    {
        if (string.IsNullOrWhiteSpace(content))
        {
            throw new DomainException("placement-question-content-required", "Placement question content is required.");
        }

        if (jlptLevel is < MinJlptLevel or > MaxJlptLevel)
        {
            throw new DomainException(
                "placement-question-invalid-level",
                $"Placement question JLPT level must be between {MinJlptLevel} (N1) and {MaxJlptLevel} (N5).");
        }

        if (kanjiId is <= 0)
        {
            throw new DomainException("placement-question-invalid-kanji", "KanjiId must be positive when specified.");
        }

        Content = content.Trim();
        JlptLevel = jlptLevel;
        KanjiId = kanjiId;
    }

    public void ReplaceOptions(IEnumerable<(string OptionText, bool IsCorrect)> options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var items = options.ToList();
        if (items.Count < 2)
        {
            throw new DomainException(
                "placement-question-invalid-options",
                "A placement question must contain at least 2 answer options.");
        }

        var correctCount = items.Count(x => x.IsCorrect);
        if (correctCount != 1)
        {
            throw new DomainException(
                "placement-question-invalid-options",
                "A placement question must have exactly 1 correct answer option.");
        }

        var built = items
            .Select(x => new PlacementOption(Id, x.OptionText, x.IsCorrect))
            .ToList();

        _options.Clear();
        _options.AddRange(built);
    }

    public void SetActive(bool isActive)
    {
        IsActive = isActive;
    }
}
