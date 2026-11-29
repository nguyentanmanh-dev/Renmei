using Renmei.Domain.Enums;

namespace Renmei.Domain.Content;

public class KanjiMeaning
{
    private KanjiMeaning() { }

    public KanjiMeaning(
        int kanjiId,
        MeaningType type,
        string text,
        bool isPrimary = false,
        int sortOrder = 0,
        string language = "vi")
    {
        if (string.IsNullOrWhiteSpace(text)) throw new ArgumentException("Meaning text is required.", nameof(text));
        if (string.IsNullOrWhiteSpace(language)) throw new ArgumentException("Language is required.", nameof(language));

        KanjiId = kanjiId;
        Language = language.Trim().ToLowerInvariant();
        Type = type;
        Text = text.Trim();
        IsPrimary = isPrimary;
        SortOrder = sortOrder;
    }

    public int Id { get; private set; }
    public int KanjiId { get; private set; }
    public string Language { get; private set; } = "vi";
    public MeaningType Type { get; private set; }
    public string Text { get; private set; } = null!;
    public bool IsPrimary { get; private set; }
    public int SortOrder { get; private set; }
}
