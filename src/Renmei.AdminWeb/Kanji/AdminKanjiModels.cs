using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Renmei.AdminWeb.Kanji;

public static class AdminReadingTypes
{
    public const string On = "On";
    public const string Kun = "Kun";

    public static readonly IReadOnlyList<string> All = [On, Kun];

    public static string? TryNormalize(string? rawType)
    {
        if (string.IsNullOrWhiteSpace(rawType))
        {
            return null;
        }

        var trimmed = rawType.Trim();
        return All.FirstOrDefault(t => string.Equals(t, trimmed, StringComparison.OrdinalIgnoreCase));
    }

    public static string GetVietnameseLabel(string? type)
        => TryNormalize(type) switch
        {
            On => "On (Âm Hán Nhật — Onyomi)",
            Kun => "Kun (Âm Thuần Nhật — Kunyomi)",
            _ => string.IsNullOrWhiteSpace(type) ? On : type.Trim()
        };
}

public static class AdminMeaningTypes
{
    public const string HanViet = "HanViet";
    public const string Meaning = "Meaning";

    public static readonly IReadOnlyList<string> All = [HanViet, Meaning];

    public static string? TryNormalize(string? rawType)
    {
        if (string.IsNullOrWhiteSpace(rawType))
        {
            return null;
        }

        var trimmed = rawType.Trim();
        return All.FirstOrDefault(t => string.Equals(t, trimmed, StringComparison.OrdinalIgnoreCase));
    }

    public static string GetVietnameseLabel(string? type)
        => TryNormalize(type) switch
        {
            HanViet => "HanViet (Âm Hán Việt)",
            Meaning => "Meaning (Nghĩa giải thích)",
            _ => string.IsNullOrWhiteSpace(type) ? Meaning : type.Trim()
        };
}

public static class AdminMeaningLanguages
{
    public const string Vietnamese = "vi";
    public const string English = "en";

    public static readonly IReadOnlyList<string> All = [Vietnamese, English];

    public static string? TryNormalize(string? rawLanguage)
    {
        if (string.IsNullOrWhiteSpace(rawLanguage))
        {
            return null;
        }

        var trimmed = rawLanguage.Trim().ToLowerInvariant();
        return All.FirstOrDefault(l => string.Equals(l, trimmed, StringComparison.Ordinal));
    }

    public static string GetVietnameseLabel(string? language)
        => TryNormalize(language) switch
        {
            Vietnamese => "Tiếng Việt (vi)",
            English => "Tiếng Anh (en)",
            _ => string.IsNullOrWhiteSpace(language) ? Vietnamese : language.Trim()
        };
}

public enum AdminKanjiStrokeMediaKind
{
    None,
    Video,
    AnimatedImage,
    ExternalLink
}

public static class AdminKanjiContentRules
{
    public const int MaxCollectionItems = 50;
    public const int MaxMnemonicLength = 500;
    public const int MaxMediaUrlLength = 500;
    public const int MaxStrokeCount = 64;

    public static bool IsSingleNonWhitespaceRune(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        var normalized = raw.Trim().Normalize(NormalizationForm.FormC);
        return normalized.Length > 0
               && !normalized.Any(char.IsWhiteSpace)
               && normalized.EnumerateRunes().Count() == 1;
    }

    public static bool TryGetUnicodeHex(string? rawCharacter, out string unicodeHex)
    {
        if (!IsSingleNonWhitespaceRune(rawCharacter))
        {
            unicodeHex = string.Empty;
            return false;
        }

        var normalized = rawCharacter!.Trim().Normalize(NormalizationForm.FormC);
        var enumerator = normalized.EnumerateRunes();
        if (!enumerator.MoveNext())
        {
            unicodeHex = string.Empty;
            return false;
        }

        unicodeHex = enumerator.Current.Value.ToString("x4", CultureInfo.InvariantCulture);
        return true;
    }

    public static string? BuildAdr006ImageUrl(string? rawCharacter, int jlptLevel)
        => TryGetUnicodeHex(rawCharacter, out var hex) && AdminJlptLevels.IsValid(jlptLevel)
            ? string.Create(CultureInfo.InvariantCulture, $"/media/n{jlptLevel}/image/{hex}.webp")
            : null;

    public static string? BuildAdr006StrokeAnimationUrl(
        string? rawCharacter,
        int jlptLevel,
        string extension = "mp4")
    {
        if (!TryGetUnicodeHex(rawCharacter, out var hex) || !AdminJlptLevels.IsValid(jlptLevel))
        {
            return null;
        }

        var ext = NormalizeMediaExtension(extension, fallback: "mp4");
        return string.Create(CultureInfo.InvariantCulture, $"/media/n{jlptLevel}/stroke/{hex}.{ext}");
    }

    public static string? BuildAdr006AudioUrl(
        string? rawCharacter,
        int jlptLevel,
        string extension = "mp3")
    {
        if (!TryGetUnicodeHex(rawCharacter, out var hex) || !AdminJlptLevels.IsValid(jlptLevel))
        {
            return null;
        }

        var ext = NormalizeMediaExtension(extension, fallback: "mp3");
        return string.Create(CultureInfo.InvariantCulture, $"/media/n{jlptLevel}/audio/{hex}-1.{ext}");
    }

    public static bool IsSafeMediaUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return true;
        }

        var trimmed = url.Trim();
        if (trimmed.Length > MaxMediaUrlLength)
        {
            return false;
        }

        if (trimmed.StartsWith('/') && !trimmed.StartsWith("//", StringComparison.Ordinal))
        {
            return true;
        }

        return Uri.TryCreate(trimmed, UriKind.Absolute, out var uri)
               && string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsNonEmptySafeMediaUrl(string? url)
        => !string.IsNullOrWhiteSpace(url) && IsSafeMediaUrl(url);

    public static string? ResolveSafePreviewUrl(string? url, string? apiBaseUrl = null)
    {
        if (!IsNonEmptySafeMediaUrl(url))
        {
            return null;
        }

        var trimmed = url!.Trim();
        if (trimmed.StartsWith('/'))
        {
            if (!string.IsNullOrWhiteSpace(apiBaseUrl)
                && Uri.TryCreate(apiBaseUrl.Trim(), UriKind.Absolute, out var baseUri)
                && (string.Equals(baseUri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(baseUri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)))
            {
                return $"{apiBaseUrl.Trim().TrimEnd('/')}{trimmed}";
            }

            return trimmed;
        }

        return trimmed;
    }

    public static AdminKanjiStrokeMediaKind ClassifyStrokeMediaKind(string? url)
    {
        if (!IsNonEmptySafeMediaUrl(url))
        {
            return AdminKanjiStrokeMediaKind.None;
        }

        var pathPart = StripQueryAndFragment(url!.Trim());
        if (pathPart.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase)
            || pathPart.EndsWith(".webm", StringComparison.OrdinalIgnoreCase))
        {
            return AdminKanjiStrokeMediaKind.Video;
        }

        if (pathPart.EndsWith(".gif", StringComparison.OrdinalIgnoreCase)
            || pathPart.EndsWith(".webp", StringComparison.OrdinalIgnoreCase)
            || pathPart.EndsWith(".svg", StringComparison.OrdinalIgnoreCase)
            || pathPart.EndsWith(".apng", StringComparison.OrdinalIgnoreCase)
            || pathPart.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
        {
            return AdminKanjiStrokeMediaKind.AnimatedImage;
        }

        return AdminKanjiStrokeMediaKind.ExternalLink;
    }

    private static string StripQueryAndFragment(string raw)
    {
        var cut = raw.IndexOfAny(['?', '#']);
        return cut >= 0 ? raw[..cut] : raw;
    }

    private static string NormalizeMediaExtension(string? rawExtension, string fallback)
    {
        if (string.IsNullOrWhiteSpace(rawExtension))
        {
            return fallback;
        }

        var cleaned = rawExtension.Trim().TrimStart('.').ToLowerInvariant();
        return cleaned.Length > 0 && cleaned.All(char.IsLetterOrDigit)
            ? cleaned
            : fallback;
    }

    public static bool IsValidKanaReading(string? reading)
    {
        if (string.IsNullOrWhiteSpace(reading))
        {
            return false;
        }

        var normalized = reading.Trim().Normalize(NormalizationForm.FormC);
        if (normalized.Length > 50)
        {
            return false;
        }

        var hasKanaLetter = false;
        foreach (var rune in normalized.EnumerateRunes())
        {
            var code = rune.Value;
            if (IsHiraganaLetter(code) || IsKatakanaLetter(code))
            {
                hasKanaLetter = true;
                continue;
            }

            if (IsAllowedReadingSeparator(code))
            {
                continue;
            }

            return false;
        }

        return hasKanaLetter;
    }

    private static bool IsHiraganaLetter(int code)
        => code is >= 0x3041 and <= 0x3096
           || code is 0x309D or 0x309E or 0x309F;

    private static bool IsKatakanaLetter(int code)
        => code is >= 0x30A1 and <= 0x30FA
           || code is >= 0x30FD and <= 0x30FF
           || code is >= 0x31F0 and <= 0x31FF;

    private static bool IsAllowedReadingSeparator(int code)
        => code is '.' or '-' or 0xFF0D or 0xFF0E or 0x30FB or 0x30FC or 0x301C or 0xFF5E or 0x3099 or 0x309A;
}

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
    Duplicate,
    NotEditable,
    InvalidStatusTransition,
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
    string? Reading,
    string? MeaningVi,
    string? SentenceJa);

public sealed record ApiSaveReadingRequest(
    string Type,
    string Kana,
    string? Romaji);

public sealed record ApiSaveMeaningRequest(
    string Language,
    string Type,
    string Text,
    int SortOrder = 0);

public sealed record ApiSaveExampleWordRequest(
    string Word,
    string Reading,
    string MeaningVi,
    string? SentenceJa);

public sealed record ApiSaveKanjiRequest(
    string Character,
    int JlptLevel,
    int? StrokeCount,
    string? Radical,
    string? MnemonicVi,
    string? MnemonicImageUrl,
    string? StrokeOrderAnimationUrl,
    string? AudioUrl,
    int? SourceId,
    IReadOnlyList<ApiSaveReadingRequest> Readings,
    IReadOnlyList<ApiSaveMeaningRequest> Meanings,
    IReadOnlyList<ApiSaveExampleWordRequest> ExampleWords);

public sealed record ApiReturnDraftKanjiRequest(string? Reason = null);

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

public sealed class AdminKanjiReadingRowDraft
{
    public string Type { get; set; } = AdminReadingTypes.On;

    public string Kana { get; set; } = string.Empty;

    public string? Romaji { get; set; }
}

public sealed class AdminKanjiMeaningRowDraft
{
    public string Language { get; set; } = AdminMeaningLanguages.Vietnamese;

    public string Type { get; set; } = AdminMeaningTypes.Meaning;

    public string Text { get; set; } = string.Empty;
}

public sealed class AdminKanjiExampleRowDraft
{
    public string Word { get; set; } = string.Empty;

    public string Reading { get; set; } = string.Empty;

    public string MeaningVi { get; set; } = string.Empty;

    public string? SentenceJa { get; set; }
}

public sealed class AdminKanjiEditFormDraft
{
    private static readonly JsonSerializerOptions SnapshotOptions = new(JsonSerializerDefaults.Web);
    private string? _originalCharacter;
    private string? _baselineSnapshotJson;

    public int? Id { get; private set; }

    public bool IsCreateMode => !Id.HasValue;

    public string Character { get; set; } = string.Empty;

    public int JlptLevel { get; set; } = 5;

    public int? StrokeCount { get; set; }

    public string? Radical { get; set; }

    public string? MnemonicVi { get; set; }

    public string? MnemonicImageUrl { get; set; }

    public string? StrokeOrderAnimationUrl { get; set; }

    public string? AudioUrl { get; set; }

    public int? SourceId { get; set; }

    public string Status { get; private set; } = AdminKanjiStatuses.Draft;

    public int Version { get; private set; } = 1;

    public string ETag { get; private set; } = string.Empty;

    public List<AdminKanjiReadingRowDraft> Readings { get; } = [];

    public List<AdminKanjiMeaningRowDraft> Meanings { get; } = [];

    public List<AdminKanjiExampleRowDraft> ExampleWords { get; } = [];

    public bool IsDraft
        => string.Equals(Status, AdminKanjiStatuses.Draft, StringComparison.OrdinalIgnoreCase);

    public bool IsInReview
        => string.Equals(Status, AdminKanjiStatuses.InReview, StringComparison.OrdinalIgnoreCase);

    public bool IsPublished
        => string.Equals(Status, AdminKanjiStatuses.Published, StringComparison.OrdinalIgnoreCase);

    public bool IsArchived
        => string.Equals(Status, AdminKanjiStatuses.Archived, StringComparison.OrdinalIgnoreCase);

    public bool IsEditable => !IsArchived;

    public string VersionLabel
        => string.Create(CultureInfo.InvariantCulture, $"v{Math.Max(1, Version)}");

    public bool HasValidReadings
        => Readings.Count > 0
           && Readings.All(r => AdminReadingTypes.TryNormalize(r.Type) is not null
                                && AdminKanjiContentRules.IsValidKanaReading(r.Kana));

    public bool HasValidMeanings
        => Meanings.Count > 0
           && Meanings.All(m => AdminMeaningLanguages.TryNormalize(m.Language) is not null
                                && AdminMeaningTypes.TryNormalize(m.Type) is not null
                                && !string.IsNullOrWhiteSpace(m.Text)
                                && m.Text.Trim().Length <= 300);

    public bool HasValidImage
        => AdminKanjiContentRules.IsNonEmptySafeMediaUrl(MnemonicImageUrl);

    public bool HasValidStrokeAnimation
        => AdminKanjiContentRules.IsNonEmptySafeMediaUrl(StrokeOrderAnimationUrl);

    public bool HasValidAudio
        => AdminKanjiContentRules.IsNonEmptySafeMediaUrl(AudioUrl);

    public int CompletedMediaCount
        => (HasValidImage ? 1 : 0) + (HasValidStrokeAnimation ? 1 : 0) + (HasValidAudio ? 1 : 0);

    public int MnemonicCharacterCount
        => string.IsNullOrWhiteSpace(MnemonicVi) ? 0 : MnemonicVi.Trim().Length;

    public bool HasMnemonicStory
        => !string.IsNullOrWhiteSpace(MnemonicVi)
           && MnemonicVi.Trim().Length <= AdminKanjiContentRules.MaxMnemonicLength;

    public bool HasValidStrokeCount
        => StrokeCount is > 0 and <= AdminKanjiContentRules.MaxStrokeCount;

    public string? UnicodeHex
        => AdminKanjiContentRules.TryGetUnicodeHex(Character, out var hex) ? hex : null;

    public string? UnicodeCodePointLabel
        => UnicodeHex is { } hex
            ? string.Create(CultureInfo.InvariantCulture, $"U+{hex.ToUpperInvariant()}")
            : null;

    public bool CanSuggestAdr006MediaPaths
        => UnicodeHex is not null && AdminJlptLevels.IsValid(JlptLevel);

    public AdminKanjiStrokeMediaKind StrokeMediaKind
        => AdminKanjiContentRules.ClassifyStrokeMediaKind(StrokeOrderAnimationUrl);

    public string? PrimaryExampleSummary
    {
        get
        {
            var primary = ExampleWords.FirstOrDefault(e => !string.IsNullOrWhiteSpace(e.Word));
            if (primary is null)
            {
                return null;
            }

            var word = primary.Word.Trim();
            var reading = string.IsNullOrWhiteSpace(primary.Reading) ? null : primary.Reading.Trim();
            var meaning = string.IsNullOrWhiteSpace(primary.MeaningVi) ? null : primary.MeaningVi.Trim();

            return (reading, meaning) switch
            {
                (not null, not null) => $"{word} ({reading}) — {meaning}",
                (not null, null) => $"{word} ({reading})",
                (null, not null) => $"{word} — {meaning}",
                _ => word
            };
        }
    }

    public bool IsReadyForReview
        => HasValidReadings && HasValidMeanings;

    public bool IsReadyForPublish
        => IsReadyForReview && HasValidImage && HasValidStrokeAnimation && HasValidAudio;

    public bool HasUnsavedChanges
        => IsCreateMode
           || !string.Equals(
               JsonSerializer.Serialize(ToApiSaveRequest(), SnapshotOptions),
               _baselineSnapshotJson,
               StringComparison.Ordinal);

    public static AdminKanjiEditFormDraft CreateNewDraft()
        => new();

    public static AdminKanjiEditFormDraft FromDetail(AdminKanjiDetailDto detail, string eTag)
    {
        ArgumentNullException.ThrowIfNull(detail);

        var draft = new AdminKanjiEditFormDraft();
        draft.ApplySavedDetail(detail, eTag);
        return draft;
    }

    public void ApplySavedDetail(AdminKanjiDetailDto detail, string eTag)
    {
        ArgumentNullException.ThrowIfNull(detail);

        Id = detail.Id;
        _originalCharacter = detail.Character;
        Character = detail.Character;
        JlptLevel = detail.JlptLevel;
        StrokeCount = detail.StrokeCount;
        Radical = detail.Radical;
        MnemonicVi = detail.MnemonicVi;
        MnemonicImageUrl = detail.MnemonicImageUrl;
        StrokeOrderAnimationUrl = detail.StrokeOrderAnimationUrl;
        AudioUrl = detail.AudioUrl;
        SourceId = detail.SourceId;
        Status = AdminKanjiStatuses.TryNormalize(detail.Status) ?? detail.Status;
        Version = Math.Max(1, detail.Version);
        ETag = eTag ?? string.Empty;

        Readings.Clear();
        foreach (var r in detail.Readings ?? [])
        {
            Readings.Add(new AdminKanjiReadingRowDraft
            {
                Type = AdminReadingTypes.TryNormalize(r.Type) ?? AdminReadingTypes.On,
                Kana = r.Kana ?? string.Empty,
                Romaji = r.Romaji
            });
        }

        Meanings.Clear();
        foreach (var m in detail.Meanings ?? [])
        {
            Meanings.Add(new AdminKanjiMeaningRowDraft
            {
                Language = AdminMeaningLanguages.TryNormalize(m.Language) ?? AdminMeaningLanguages.Vietnamese,
                Type = AdminMeaningTypes.TryNormalize(m.Type) ?? AdminMeaningTypes.Meaning,
                Text = m.Text ?? string.Empty
            });
        }

        ExampleWords.Clear();
        foreach (var e in detail.ExampleWords ?? [])
        {
            ExampleWords.Add(new AdminKanjiExampleRowDraft
            {
                Word = e.Word ?? string.Empty,
                Reading = e.Reading ?? string.Empty,
                MeaningVi = e.MeaningVi ?? string.Empty,
                SentenceJa = e.SentenceJa
            });
        }

        _baselineSnapshotJson = JsonSerializer.Serialize(ToApiSaveRequest(), SnapshotOptions);
    }

    public void AddReading(
        string type = AdminReadingTypes.On,
        string kana = "",
        string? romaji = null)
    {
        if (Readings.Count >= AdminKanjiContentRules.MaxCollectionItems)
        {
            return;
        }

        Readings.Add(new AdminKanjiReadingRowDraft
        {
            Type = AdminReadingTypes.TryNormalize(type) ?? AdminReadingTypes.On,
            Kana = kana,
            Romaji = romaji
        });
    }

    public void RemoveReadingAt(int index)
    {
        if (index >= 0 && index < Readings.Count)
        {
            Readings.RemoveAt(index);
        }
    }

    public void AddMeaning(
        string type = AdminMeaningTypes.Meaning,
        string language = AdminMeaningLanguages.Vietnamese,
        string text = "")
    {
        if (Meanings.Count >= AdminKanjiContentRules.MaxCollectionItems)
        {
            return;
        }

        Meanings.Add(new AdminKanjiMeaningRowDraft
        {
            Type = AdminMeaningTypes.TryNormalize(type) ?? AdminMeaningTypes.Meaning,
            Language = AdminMeaningLanguages.TryNormalize(language) ?? AdminMeaningLanguages.Vietnamese,
            Text = text
        });
    }

    public void RemoveMeaningAt(int index)
    {
        if (index >= 0 && index < Meanings.Count)
        {
            Meanings.RemoveAt(index);
        }
    }

    public void AddExampleWord(
        string word = "",
        string reading = "",
        string meaningVi = "",
        string? sentenceJa = null)
    {
        if (ExampleWords.Count >= AdminKanjiContentRules.MaxCollectionItems)
        {
            return;
        }

        ExampleWords.Add(new AdminKanjiExampleRowDraft
        {
            Word = word,
            Reading = reading,
            MeaningVi = meaningVi,
            SentenceJa = sentenceJa
        });
    }

    public void RemoveExampleWordAt(int index)
    {
        if (index >= 0 && index < ExampleWords.Count)
        {
            ExampleWords.RemoveAt(index);
        }
    }

    public void ApplySuggestedImageUrl()
    {
        if (AdminKanjiContentRules.BuildAdr006ImageUrl(Character, JlptLevel) is { } suggested)
        {
            MnemonicImageUrl = suggested;
        }
    }

    public void ApplySuggestedStrokeAnimationUrl(string extension = "mp4")
    {
        if (AdminKanjiContentRules.BuildAdr006StrokeAnimationUrl(Character, JlptLevel, extension) is { } suggested)
        {
            StrokeOrderAnimationUrl = suggested;
        }
    }

    public void ApplySuggestedAudioUrl(string extension = "mp3")
    {
        if (AdminKanjiContentRules.BuildAdr006AudioUrl(Character, JlptLevel, extension) is { } suggested)
        {
            AudioUrl = suggested;
        }
    }

    public void AutofillMissingAdr006MediaUrls()
    {
        if (!CanSuggestAdr006MediaPaths)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(MnemonicImageUrl))
        {
            ApplySuggestedImageUrl();
        }

        if (string.IsNullOrWhiteSpace(StrokeOrderAnimationUrl))
        {
            ApplySuggestedStrokeAnimationUrl("mp4");
        }

        if (string.IsNullOrWhiteSpace(AudioUrl))
        {
            ApplySuggestedAudioUrl("mp3");
        }
    }

    public string? GetStrokeCountValidationError()
        => StrokeCount is <= 0 or > AdminKanjiContentRules.MaxStrokeCount
            ? $"Số nét viết phải nằm trong khoảng từ 1 đến {AdminKanjiContentRules.MaxStrokeCount}."
            : null;

    public string? GetMnemonicValidationError()
        => !string.IsNullOrWhiteSpace(MnemonicVi) && MnemonicVi.Trim().Length > AdminKanjiContentRules.MaxMnemonicLength
            ? $"Câu chuyện gợi nhớ không được vượt quá {AdminKanjiContentRules.MaxMnemonicLength} ký tự."
            : null;

    public string? GetImageUrlValidationError()
        => !string.IsNullOrWhiteSpace(MnemonicImageUrl) && !AdminKanjiContentRules.IsSafeMediaUrl(MnemonicImageUrl)
            ? "Đường dẫn hình minh họa phải bắt đầu bằng /... hoặc https:// (tối đa 500 ký tự)."
            : null;

    public string? GetStrokeAnimationUrlValidationError()
        => !string.IsNullOrWhiteSpace(StrokeOrderAnimationUrl) && !AdminKanjiContentRules.IsSafeMediaUrl(StrokeOrderAnimationUrl)
            ? "Đường dẫn nét viết phải bắt đầu bằng /... hoặc https:// (tối đa 500 ký tự)."
            : null;

    public string? GetAudioUrlValidationError()
        => !string.IsNullOrWhiteSpace(AudioUrl) && !AdminKanjiContentRules.IsSafeMediaUrl(AudioUrl)
            ? "Đường dẫn âm thanh phải bắt đầu bằng /... hoặc https:// (tối đa 500 ký tự)."
            : null;

    public IReadOnlyList<string> GetMissingReviewItemsVi()
    {
        var missing = new List<string>(2);
        if (!HasValidReadings)
        {
            missing.Add("Phiên âm Hiragana/Katakana");
        }

        if (!HasValidMeanings)
        {
            missing.Add("Âm Hán Việt / Nghĩa");
        }

        return missing;
    }

    public IReadOnlyList<string> GetMissingPublishItemsVi()
    {
        var missing = new List<string>(5);
        if (!HasValidImage)
        {
            missing.Add("Hình minh họa");
        }

        if (!HasValidStrokeAnimation)
        {
            missing.Add("GIF nét viết");
        }

        if (!HasValidAudio)
        {
            missing.Add("Âm thanh");
        }

        if (!HasValidReadings)
        {
            missing.Add("Phiên âm Hiragana/Katakana");
        }

        if (!HasValidMeanings)
        {
            missing.Add("Âm Hán Việt / Nghĩa");
        }

        return missing;
    }

    public bool TryValidateForSave(out string? errorCode, out string? errorMessage)
    {
        if (IsArchived)
        {
            errorCode = "kanji-not-editable";
            errorMessage = "Chữ Kanji đang ở trạng thái Archived (Lưu trữ) nên không thể chỉnh sửa.";
            return false;
        }

        if (!AdminKanjiContentRules.IsSingleNonWhitespaceRune(Character))
        {
            errorCode = "invalid-kanji-character";
            errorMessage = "Chữ Kanji phải là đúng 1 ký tự Unicode hợp lệ (không chứa khoảng trắng).";
            return false;
        }

        var normalizedChar = Character.Trim().Normalize(NormalizationForm.FormC);
        if (!IsCreateMode
            && _originalCharacter is not null
            && !string.Equals(normalizedChar, _originalCharacter, StringComparison.Ordinal))
        {
            errorCode = "invalid-kanji-character";
            errorMessage = "Không được thay đổi mặt chữ Kanji của bản ghi đã tạo.";
            return false;
        }

        if (!AdminJlptLevels.IsValid(JlptLevel))
        {
            errorCode = "invalid-jlpt-level";
            errorMessage = "Cấp độ JLPT chỉ hỗ trợ từ N5 (5) đến N1 (1).";
            return false;
        }

        if (StrokeCount is <= 0 or > AdminKanjiContentRules.MaxStrokeCount)
        {
            errorCode = "invalid-stroke-count";
            errorMessage = $"Số nét viết (StrokeCount) phải nằm trong khoảng từ 1 đến {AdminKanjiContentRules.MaxStrokeCount}.";
            return false;
        }

        if (!string.IsNullOrWhiteSpace(Radical) && Radical.Trim().Length > 4)
        {
            errorCode = "invalid-radical";
            errorMessage = "Bộ thủ (Radical) không được vượt quá 4 ký tự.";
            return false;
        }

        if (!string.IsNullOrWhiteSpace(MnemonicVi) && MnemonicVi.Trim().Length > 500)
        {
            errorCode = "invalid-mnemonic";
            errorMessage = "Câu chuyện gợi nhớ (MnemonicVi) không được vượt quá 500 ký tự.";
            return false;
        }

        if (!AdminKanjiContentRules.IsSafeMediaUrl(MnemonicImageUrl)
            || !AdminKanjiContentRules.IsSafeMediaUrl(StrokeOrderAnimationUrl)
            || !AdminKanjiContentRules.IsSafeMediaUrl(AudioUrl))
        {
            errorCode = "invalid-media-url";
            errorMessage = "Đường dẫn học liệu Media phải là đường dẫn tương đối (/...) hoặc URL https:// tối đa 500 ký tự.";
            return false;
        }

        if (Readings.Count > AdminKanjiContentRules.MaxCollectionItems)
        {
            errorCode = "invalid-readings-count";
            errorMessage = $"Danh sách cách đọc không được vượt quá {AdminKanjiContentRules.MaxCollectionItems} dòng.";
            return false;
        }

        for (var i = 0; i < Readings.Count; i++)
        {
            var r = Readings[i];
            if (AdminReadingTypes.TryNormalize(r.Type) is null)
            {
                errorCode = "invalid-reading-type";
                errorMessage = $"Dòng cách đọc #{i + 1}: Loại âm đọc chỉ hỗ trợ On hoặc Kun.";
                return false;
            }

            if (!AdminKanjiContentRules.IsValidKanaReading(r.Kana))
            {
                errorCode = "invalid-reading-kana";
                errorMessage = $"Dòng cách đọc #{i + 1}: Phiên âm Kana bắt buộc nhập chữ Hiragana hoặc Katakana hợp lệ (tối đa 50 ký tự).";
                return false;
            }

            if (!string.IsNullOrWhiteSpace(r.Romaji) && r.Romaji.Trim().Length > 50)
            {
                errorCode = "invalid-reading-romaji";
                errorMessage = $"Dòng cách đọc #{i + 1}: Romaji không được vượt quá 50 ký tự.";
                return false;
            }
        }

        if (Meanings.Count > AdminKanjiContentRules.MaxCollectionItems)
        {
            errorCode = "invalid-meanings-count";
            errorMessage = $"Danh sách nghĩa không được vượt quá {AdminKanjiContentRules.MaxCollectionItems} dòng.";
            return false;
        }

        for (var i = 0; i < Meanings.Count; i++)
        {
            var m = Meanings[i];
            if (AdminMeaningLanguages.TryNormalize(m.Language) is null)
            {
                errorCode = "invalid-meaning-language";
                errorMessage = $"Dòng nghĩa #{i + 1}: Ngôn ngữ chỉ hỗ trợ Tiếng Việt (vi) hoặc Tiếng Anh (en).";
                return false;
            }

            if (AdminMeaningTypes.TryNormalize(m.Type) is null)
            {
                errorCode = "invalid-meaning-type";
                errorMessage = $"Dòng nghĩa #{i + 1}: Phân loại nghĩa chỉ hỗ trợ HanViet hoặc Meaning.";
                return false;
            }

            if (string.IsNullOrWhiteSpace(m.Text) || m.Text.Trim().Length > 300)
            {
                errorCode = "invalid-meaning-text";
                errorMessage = $"Dòng nghĩa #{i + 1}: Nội dung nghĩa / âm Hán Việt không được để trống và tối đa 300 ký tự.";
                return false;
            }
        }

        if (ExampleWords.Count > AdminKanjiContentRules.MaxCollectionItems)
        {
            errorCode = "invalid-examples-count";
            errorMessage = $"Danh sách từ vựng ví dụ không được vượt quá {AdminKanjiContentRules.MaxCollectionItems} dòng.";
            return false;
        }

        for (var i = 0; i < ExampleWords.Count; i++)
        {
            var e = ExampleWords[i];
            if (string.IsNullOrWhiteSpace(e.Word) || e.Word.Trim().Length > 100)
            {
                errorCode = "invalid-example-word";
                errorMessage = $"Dòng ví dụ #{i + 1}: Từ vựng tiếng Nhật (Word) bắt buộc nhập và tối đa 100 ký tự.";
                return false;
            }

            if (string.IsNullOrWhiteSpace(e.Reading) || e.Reading.Trim().Length > 100)
            {
                errorCode = "invalid-example-reading";
                errorMessage = $"Dòng ví dụ #{i + 1}: Cách đọc từ vựng (Reading) bắt buộc nhập và tối đa 100 ký tự.";
                return false;
            }

            if (string.IsNullOrWhiteSpace(e.MeaningVi) || e.MeaningVi.Trim().Length > 300)
            {
                errorCode = "invalid-example-meaning";
                errorMessage = $"Dòng ví dụ #{i + 1}: Nghĩa tiếng Việt của ví dụ bắt buộc nhập và tối đa 300 ký tự.";
                return false;
            }

            if (!string.IsNullOrWhiteSpace(e.SentenceJa) && e.SentenceJa.Trim().Length > 500)
            {
                errorCode = "invalid-example-sentence";
                errorMessage = $"Dòng ví dụ #{i + 1}: Câu ví dụ tiếng Nhật không được vượt quá 500 ký tự.";
                return false;
            }
        }

        if (IsPublished && !IsReadyForPublish)
        {
            var missing = string.Join(", ", GetMissingPublishItemsVi());
            errorCode = "kanji-incomplete-content";
            errorMessage =
                $"Chữ Kanji đang ở trạng thái Published bắt buộc giữ đủ điều kiện FR-005 AC-01 (đang thiếu: {missing}).";
            return false;
        }

        if (IsInReview && !IsReadyForReview)
        {
            var missing = string.Join(", ", GetMissingReviewItemsVi());
            errorCode = "kanji-incomplete-content";
            errorMessage =
                $"Chữ Kanji đang ở trạng thái InReview cần đủ nội dung tối thiểu để xét duyệt (đang thiếu: {missing}).";
            return false;
        }

        errorCode = null;
        errorMessage = null;
        return true;
    }

    public ApiSaveKanjiRequest ToApiSaveRequest()
        => new(
            Character: NormalizeRequired(Character),
            JlptLevel: JlptLevel,
            StrokeCount: StrokeCount,
            Radical: NormalizeOptional(Radical),
            MnemonicVi: NormalizeOptional(MnemonicVi),
            MnemonicImageUrl: NormalizeOptional(MnemonicImageUrl),
            StrokeOrderAnimationUrl: NormalizeOptional(StrokeOrderAnimationUrl),
            AudioUrl: NormalizeOptional(AudioUrl),
            SourceId: SourceId,
            Readings: Readings
                .Select(r => new ApiSaveReadingRequest(
                    Type: AdminReadingTypes.TryNormalize(r.Type) ?? AdminReadingTypes.On,
                    Kana: NormalizeRequired(r.Kana),
                    Romaji: NormalizeOptional(r.Romaji)))
                .ToList(),
            Meanings: Meanings
                .Select((m, idx) => new ApiSaveMeaningRequest(
                    Language: AdminMeaningLanguages.TryNormalize(m.Language) ?? AdminMeaningLanguages.Vietnamese,
                    Type: AdminMeaningTypes.TryNormalize(m.Type) ?? AdminMeaningTypes.Meaning,
                    Text: NormalizeRequired(m.Text),
                    SortOrder: idx))
                .ToList(),
            ExampleWords: ExampleWords
                .Select(e => new ApiSaveExampleWordRequest(
                    Word: NormalizeRequired(e.Word),
                    Reading: NormalizeRequired(e.Reading),
                    MeaningVi: NormalizeRequired(e.MeaningVi),
                    SentenceJa: NormalizeOptional(e.SentenceJa)))
                .ToList());

    private static string NormalizeRequired(string? value)
        => string.IsNullOrWhiteSpace(value)
            ? string.Empty
            : value.Trim().Normalize(NormalizationForm.FormC);

    private static string? NormalizeOptional(string? value)
        => string.IsNullOrWhiteSpace(value)
            ? null
            : value.Trim().Normalize(NormalizationForm.FormC);
}
