using System.Globalization;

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
    ApiUnavailable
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
