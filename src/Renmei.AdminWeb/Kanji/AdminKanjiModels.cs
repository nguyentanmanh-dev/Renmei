using System.Globalization;
using System.Text.Json;

namespace Renmei.AdminWeb.Kanji;

public static class AdminKanjiStatuses
{
    public const string Draft = "Draft";
    public const string InReview = "InReview";
    public const string Published = "Published";
    public const string Archived = "Archived";

    public static readonly IReadOnlyList<string> All =
    [
        Draft,
        InReview,
        Published,
        Archived
    ];

    public static string? TryNormalize(string? rawStatus)
    {
        if (string.IsNullOrWhiteSpace(rawStatus))
        {
            return null;
        }

        var trimmed = rawStatus.Trim();
        return All.FirstOrDefault(s => string.Equals(s, trimmed, StringComparison.OrdinalIgnoreCase));
    }

    public static string GetVietnameseLabel(string? status)
        => TryNormalize(status) switch
        {
            Draft => "Draft (Bản nháp)",
            InReview => "InReview (Chờ duyệt)",
            Published => "Published (Đã xuất bản)",
            Archived => "Archived (Lưu trữ)",
            _ => string.IsNullOrWhiteSpace(status) ? "Tất cả trạng thái" : status.Trim()
        };
}

public static class AdminJlptLevels
{
    public const int MinLevel = 1;
    public const int MaxLevel = 5;

    public static readonly IReadOnlyList<int> OrderedFromEasiest = [5, 4, 3, 2, 1];

    public static bool IsValid(int level)
        => level is >= MinLevel and <= MaxLevel;

    public static bool TryParseFilter(string? rawLevel, out int? parsedLevel)
    {
        if (string.IsNullOrWhiteSpace(rawLevel))
        {
            parsedLevel = null;
            return true;
        }

        var trimmed = rawLevel.Trim();
        if (trimmed.StartsWith('N') || trimmed.StartsWith('n'))
        {
            trimmed = trimmed[1..];
        }

        if (int.TryParse(trimmed, NumberStyles.None, CultureInfo.InvariantCulture, out var numeric)
            && IsValid(numeric))
        {
            parsedLevel = numeric;
            return true;
        }

        parsedLevel = null;
        return false;
    }

    public static string FormatBadge(int level)
        => IsValid(level)
            ? string.Create(CultureInfo.InvariantCulture, $"N{level}")
            : string.Create(CultureInfo.InvariantCulture, $"N? ({level})");
}

public sealed record AdminKanjiQuery(
    int Page = 1,
    int PageSize = 20,
    int? Level = null,
    string? Status = null,
    string? Q = null)
{
    public const int MaxSearchLength = 50;
}

public sealed record AdminKanjiSummaryItemDto(
    int Id,
    string Character,
    int JlptLevel,
    string Status,
    int Version,
    IReadOnlyList<string>? HanViet,
    bool HasImage,
    bool HasStrokeAnimation,
    bool HasAudio)
{
    public string JlptLevelLabel => AdminJlptLevels.FormatBadge(JlptLevel);

    public string HanVietDisplay
    {
        get
        {
            if (HanViet is null || HanViet.Count == 0)
            {
                return "—";
            }

            var nonEmpty = HanViet
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .Select(x => x.Trim())
                .ToList();

            return nonEmpty.Count > 0 ? string.Join(", ", nonEmpty) : "—";
        }
    }

    public string VersionLabel
        => string.Create(CultureInfo.InvariantCulture, $"v{Math.Max(1, Version)}");

    public int CompletedMediaCount
        => (HasImage ? 1 : 0) + (HasStrokeAnimation ? 1 : 0) + (HasAudio ? 1 : 0);

    public bool HasCompleteMedia
        => HasImage && HasStrokeAnimation && HasAudio;

    public bool IsDraft
        => string.Equals(Status, AdminKanjiStatuses.Draft, StringComparison.OrdinalIgnoreCase);

    public bool IsInReview
        => string.Equals(Status, AdminKanjiStatuses.InReview, StringComparison.OrdinalIgnoreCase);

    public bool IsPublished
        => string.Equals(Status, AdminKanjiStatuses.Published, StringComparison.OrdinalIgnoreCase);

    public bool IsArchived
        => string.Equals(Status, AdminKanjiStatuses.Archived, StringComparison.OrdinalIgnoreCase);
}

public sealed record AdminPagedKanjiDto(
    IReadOnlyList<AdminKanjiSummaryItemDto> Items,
    int Page,
    int PageSize,
    int TotalItems,
    int TotalPages = 0)
{
    public int EffectiveTotalPages
        => TotalPages > 0
            ? TotalPages
            : PageSize <= 0
                ? 0
                : (int)Math.Ceiling(TotalItems / (double)PageSize);
}

public enum AdminKanjiOperationError
{
    ValidationFailed,
    Unauthorized,
    Forbidden,
    NotFound,
    RevisionNotFound,
    NotEditable,
    IncompleteContent,
    PreconditionFailed,
    PreconditionRequired,
    CorruptSnapshot,
    ApiUnavailable
}

public sealed record AdminKanjiReadingDto(
    string Type,
    string Kana,
    string? Romaji);

public sealed record AdminKanjiMeaningDto(
    string Language,
    string Type,
    string Text);

public sealed record AdminKanjiExampleWordDto(
    string Word,
    string Reading,
    string MeaningVi,
    string? SentenceJa);

public sealed record AdminKanjiDetailDto(
    int Id,
    string Character,
    int JlptLevel,
    string Status,
    int Version,
    int? StrokeCount,
    string? Radical,
    string? MnemonicVi,
    string? MnemonicImageUrl,
    string? StrokeOrderAnimationUrl,
    string? AudioUrl,
    int SourceId,
    Guid? CreatedBy,
    DateTime CreatedAt,
    DateTime? UpdatedAt,
    DateTime? PublishedAt,
    IReadOnlyList<AdminKanjiReadingDto>? Readings,
    IReadOnlyList<AdminKanjiMeaningDto>? Meanings,
    IReadOnlyList<AdminKanjiExampleWordDto>? ExampleWords,
    Guid? UpdatedBy = null,
    Guid? ReviewedBy = null,
    DateTime? ReviewedAt = null)
{
    public AdminKanjiSummaryItemDto ToSummaryItem()
    {
        var hanViet = (Meanings ?? [])
            .Where(m => string.Equals(m.Type, "HanViet", StringComparison.OrdinalIgnoreCase)
                        && !string.IsNullOrWhiteSpace(m.Text))
            .Select(m => m.Text.Trim())
            .ToList();

        return new AdminKanjiSummaryItemDto(
            Id: Id,
            Character: Character,
            JlptLevel: JlptLevel,
            Status: Status,
            Version: Version,
            HanViet: hanViet,
            HasImage: !string.IsNullOrWhiteSpace(MnemonicImageUrl),
            HasStrokeAnimation: !string.IsNullOrWhiteSpace(StrokeOrderAnimationUrl),
            HasAudio: !string.IsNullOrWhiteSpace(AudioUrl));
    }
}

public sealed record AdminKanjiDetailWithETagDto(
    AdminKanjiDetailDto Detail,
    string ETag);

public sealed record ApiRollbackKanjiRevisionRequest(string? Reason = null);

public sealed record AdminKanjiRevisionPreviewDto(
    int JlptLevel,
    string? MnemonicVi,
    string HanVietDisplay,
    int ReadingsCount,
    int MeaningsCount,
    int ExamplesCount,
    bool HasCompleteMedia,
    string PrettyJson);

public sealed record AdminKanjiRevisionItemDto(
    Guid Id,
    int KanjiId,
    int Version,
    string ContentJson,
    Guid? CreatedBy,
    DateTime CreatedAt)
{
    private static readonly JsonSerializerOptions PrettyOptions = new()
    {
        WriteIndented = true
    };

    public string VersionLabel
        => string.Create(CultureInfo.InvariantCulture, $"v{Version}");

    public AdminKanjiRevisionPreviewDto? TryParsePreview()
    {
        if (string.IsNullOrWhiteSpace(ContentJson))
        {
            return null;
        }

        try
        {
            using var doc = JsonDocument.Parse(ContentJson);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            var level = TryGetInt(root, "jlptLevel") ?? 5;
            var mnemonic = TryGetString(root, "mnemonicVi");
            var hasImg = !string.IsNullOrWhiteSpace(TryGetString(root, "mnemonicImageUrl"));
            var hasAnim = !string.IsNullOrWhiteSpace(TryGetString(root, "strokeOrderAnimationUrl"));
            var hasAudio = !string.IsNullOrWhiteSpace(TryGetString(root, "audioUrl"));

            var readingsCount = TryGetArrayCount(root, "readings");
            var examplesCount = TryGetArrayCount(root, "exampleWords");

            var hanVietValues = new List<string>();
            var meaningsCount = 0;
            if (TryGetPropertyIgnoreCase(root, "meanings", out var meaningsEl) && meaningsEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var m in meaningsEl.EnumerateArray())
                {
                    meaningsCount++;
                    var type = TryGetString(m, "type");
                    var text = TryGetString(m, "text");
                    if ((string.Equals(type, "HanViet", StringComparison.OrdinalIgnoreCase)
                         || (TryGetInt(m, "type") == 0))
                        && !string.IsNullOrWhiteSpace(text))
                    {
                        hanVietValues.Add(text.Trim());
                    }
                }
            }

            var pretty = JsonSerializer.Serialize(root, PrettyOptions);
            return new AdminKanjiRevisionPreviewDto(
                JlptLevel: level,
                MnemonicVi: mnemonic,
                HanVietDisplay: hanVietValues.Count > 0 ? string.Join(", ", hanVietValues) : "—",
                ReadingsCount: readingsCount,
                MeaningsCount: meaningsCount,
                ExamplesCount: examplesCount,
                HasCompleteMedia: hasImg && hasAnim && hasAudio,
                PrettyJson: pretty);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static bool TryGetPropertyIgnoreCase(JsonElement obj, string propertyName, out JsonElement value)
    {
        if (obj.ValueKind == JsonValueKind.Object)
        {
            foreach (var prop in obj.EnumerateObject())
            {
                if (string.Equals(prop.Name, propertyName, StringComparison.OrdinalIgnoreCase))
                {
                    value = prop.Value;
                    return true;
                }
            }
        }

        value = default;
        return false;
    }

    private static string? TryGetString(JsonElement obj, string propertyName)
        => TryGetPropertyIgnoreCase(obj, propertyName, out var el) && el.ValueKind == JsonValueKind.String
            ? el.GetString()
            : null;

    private static int? TryGetInt(JsonElement obj, string propertyName)
        => TryGetPropertyIgnoreCase(obj, propertyName, out var el)
           && el.ValueKind == JsonValueKind.Number
           && el.TryGetInt32(out var val)
            ? val
            : null;

    private static int TryGetArrayCount(JsonElement obj, string propertyName)
        => TryGetPropertyIgnoreCase(obj, propertyName, out var el) && el.ValueKind == JsonValueKind.Array
            ? el.GetArrayLength()
            : 0;
}

public sealed record AdminKanjiOperationResult<T>(
    bool IsSuccess,
    T? Value = default,
    AdminKanjiOperationError? Error = null,
    string? ErrorCode = null,
    string? ErrorMessage = null)
{
    public static AdminKanjiOperationResult<T> Success(T value)
        => new(true, value);

    public static AdminKanjiOperationResult<T> Fail(
        AdminKanjiOperationError error,
        string errorMessage,
        string? errorCode = null)
        => new(false, default, error, errorCode, errorMessage);
}
