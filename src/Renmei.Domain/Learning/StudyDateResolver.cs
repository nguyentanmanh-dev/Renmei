using Renmei.Domain.Exceptions;

namespace Renmei.Domain.Learning;

public static class StudyDateResolver
{
    public const string DefaultTimeZoneId = "UTC";
    public const int MaxTimeZoneIdLength = 64;

    private static readonly IReadOnlyDictionary<string, string> LegacyIanaAliases =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["Asia/Saigon"] = "Asia/Ho_Chi_Minh",
            ["Asia/Calcutta"] = "Asia/Kolkata",
            ["Asia/Katmandu"] = "Asia/Kathmandu",
            ["Asia/Rangoon"] = "Asia/Yangon",
            ["Europe/Kiev"] = "Europe/Kyiv",
            ["US/Pacific"] = "America/Los_Angeles",
            ["US/Eastern"] = "America/New_York",
            ["US/Central"] = "America/Chicago",
            ["US/Mountain"] = "America/Denver",
            ["Japan"] = "Asia/Tokyo"
        };

    public static DateTime NormalizeToUtc(DateTime value)
        => value.Kind switch
        {
            DateTimeKind.Utc => value,
            DateTimeKind.Local => value.ToUniversalTime(),
            _ => DateTime.SpecifyKind(value, DateTimeKind.Utc)
        };

    public static DateTime NormalizeToUtc(DateTimeOffset value)
        => DateTime.SpecifyKind(value.UtcDateTime, DateTimeKind.Utc);

    public static DateOnly ResolveStudyDate(DateTime utcDateTime, string? timeZoneId = null)
    {
        var normalizedUtc = NormalizeToUtc(utcDateTime);
        var timeZone = ResolveTimeZoneOrUtc(timeZoneId);
        var localDateTime = TimeZoneInfo.ConvertTimeFromUtc(normalizedUtc, timeZone);

        return DateOnly.FromDateTime(localDateTime);
    }

    public static DateOnly ResolveStudyDate(DateTimeOffset timestamp, string? timeZoneId = null)
        => ResolveStudyDate(NormalizeToUtc(timestamp), timeZoneId);

    /// <summary>
    /// Tính DueDate từ mốc thời gian ôn tập chuẩn UTC và múi giờ của người dùng:
    /// chuyển mốc UTC sang ngày học cục bộ theo TimeZone người dùng rồi cộng IntervalDays (hoặc giữ trong ngày nếu Quên).
    /// </summary>
    public static DateOnly CalculateDueDateFromUtc(
        DateTime reviewedAtUtc,
        int intervalDays,
        bool isRecall,
        string? timeZoneId = null)
    {
        if (intervalDays < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(intervalDays), "IntervalDays cannot be negative.");
        }

        var localStudyDate = ResolveStudyDate(reviewedAtUtc, timeZoneId);
        if (!isRecall)
        {
            return localStudyDate;
        }

        var maxAddableDays = DateOnly.MaxValue.DayNumber - localStudyDate.DayNumber;
        return localStudyDate.AddDays(Math.Min(intervalDays, maxAddableDays));
    }

    public static (DateTime StartUtc, DateTime EndUtc) GetUtcDayRange(DateOnly studyDate, string? timeZoneId = null)
    {
        var timeZone = ResolveTimeZoneOrUtc(timeZoneId);
        var startUtc = ConvertLocalMidnightToUtc(studyDate, timeZone);
        var endUtc = studyDate == DateOnly.MaxValue
            ? DateTime.SpecifyKind(DateTime.MaxValue, DateTimeKind.Utc)
            : ConvertLocalMidnightToUtc(studyDate.AddDays(1), timeZone);

        return (startUtc, endUtc);
    }

    public static bool IsValidTimeZoneId(string? timeZoneId)
        => TryResolveTimeZone(timeZoneId, out _, out _);

    public static string NormalizeTimeZoneId(string? timeZoneId)
    {
        if (!TryResolveTimeZone(timeZoneId, out _, out var canonicalId))
        {
            throw new DomainException(
                "user-invalid-timezone",
                $"TimeZone '{timeZoneId}' is not a recognized IANA or system time zone identifier.");
        }

        return canonicalId;
    }

    public static bool TryResolveTimeZone(
        string? timeZoneId,
        out TimeZoneInfo timeZone,
        out string canonicalId)
    {
        timeZone = TimeZoneInfo.Utc;
        canonicalId = DefaultTimeZoneId;

        if (string.IsNullOrWhiteSpace(timeZoneId))
        {
            return false;
        }

        var trimmed = timeZoneId.Trim();
        if (trimmed.Length > MaxTimeZoneIdLength)
        {
            return false;
        }

        if (IsUtcAlias(trimmed))
        {
            timeZone = TimeZoneInfo.Utc;
            canonicalId = DefaultTimeZoneId;
            return true;
        }

        var lookupCandidate = LegacyIanaAliases.TryGetValue(trimmed, out var mappedAlias)
            ? mappedAlias
            : trimmed;

        if (TimeZoneInfo.TryFindSystemTimeZoneById(lookupCandidate, out var directMatch))
        {
            timeZone = directMatch;
            canonicalId = ResolveCanonicalIdentifier(lookupCandidate, directMatch);
            return true;
        }

        if (TimeZoneInfo.TryConvertIanaIdToWindowsId(lookupCandidate, out var windowsId)
            && TimeZoneInfo.TryFindSystemTimeZoneById(windowsId, out var fromWindows))
        {
            timeZone = fromWindows;
            canonicalId = lookupCandidate;
            return true;
        }

        if (TimeZoneInfo.TryConvertWindowsIdToIanaId(lookupCandidate, out var ianaId)
            && TimeZoneInfo.TryFindSystemTimeZoneById(ianaId, out var fromIana))
        {
            timeZone = fromIana;
            canonicalId = ianaId;
            return true;
        }

        return false;
    }

    public static TimeZoneInfo ResolveTimeZoneOrUtc(string? timeZoneId)
        => TryResolveTimeZone(timeZoneId, out var resolved, out _)
            ? resolved
            : TimeZoneInfo.Utc;

    private static bool IsUtcAlias(string candidate)
        => string.Equals(candidate, "UTC", StringComparison.OrdinalIgnoreCase)
           || string.Equals(candidate, "Etc/UTC", StringComparison.OrdinalIgnoreCase)
           || string.Equals(candidate, "Etc/GMT", StringComparison.OrdinalIgnoreCase)
           || string.Equals(candidate, "GMT", StringComparison.OrdinalIgnoreCase)
           || string.Equals(candidate, "Z", StringComparison.OrdinalIgnoreCase);

    private static string ResolveCanonicalIdentifier(string requestedId, TimeZoneInfo resolved)
    {
        if (requestedId.Contains('/', StringComparison.Ordinal))
        {
            return requestedId;
        }

        if (TimeZoneInfo.TryConvertWindowsIdToIanaId(resolved.Id, out var ianaId)
            && !string.IsNullOrWhiteSpace(ianaId))
        {
            return LegacyIanaAliases.TryGetValue(ianaId, out var modernIana) ? modernIana : ianaId;
        }

        return resolved.Id;
    }

    private static DateTime ConvertLocalMidnightToUtc(DateOnly date, TimeZoneInfo timeZone)
    {
        var localCandidate = date.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);

        // Xử lý bước nhảy DST đúng tại 00:00 (ví dụ 00:00 nhảy thẳng lên 01:00) theo từng phút để không trượt mốc đầu ngày
        var guard = 0;
        while (timeZone.IsInvalidTime(localCandidate) && guard < 180)
        {
            localCandidate = localCandidate.AddMinutes(1);
            guard++;
        }

        if (timeZone.IsAmbiguousTime(localCandidate))
        {
            var earliestOffset = timeZone.GetAmbiguousTimeOffsets(localCandidate).Max();
            return DateTime.SpecifyKind(new DateTimeOffset(localCandidate, earliestOffset).UtcDateTime, DateTimeKind.Utc);
        }

        return DateTime.SpecifyKind(TimeZoneInfo.ConvertTimeToUtc(localCandidate, timeZone), DateTimeKind.Utc);
    }
}
