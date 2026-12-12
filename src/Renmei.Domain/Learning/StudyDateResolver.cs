namespace Renmei.Domain.Learning;

public static class StudyDateResolver
{
    public static DateOnly ResolveStudyDate(DateTime utcDateTime, string? timeZoneId = null)
    {
        var normalizedUtc = utcDateTime.Kind == DateTimeKind.Local
            ? utcDateTime.ToUniversalTime()
            : DateTime.SpecifyKind(utcDateTime, DateTimeKind.Utc);

        var timeZone = ResolveTimeZoneOrUtc(timeZoneId);
        var localDateTime = TimeZoneInfo.ConvertTimeFromUtc(normalizedUtc, timeZone);

        return DateOnly.FromDateTime(localDateTime);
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

    public static TimeZoneInfo ResolveTimeZoneOrUtc(string? timeZoneId)
    {
        if (string.IsNullOrWhiteSpace(timeZoneId))
        {
            return TimeZoneInfo.Utc;
        }

        var trimmed = timeZoneId.Trim();
        if (string.Equals(trimmed, "UTC", StringComparison.OrdinalIgnoreCase)
            || string.Equals(trimmed, "Etc/UTC", StringComparison.OrdinalIgnoreCase))
        {
            return TimeZoneInfo.Utc;
        }

        return TimeZoneInfo.TryFindSystemTimeZoneById(trimmed, out var resolved)
            ? resolved
            : TimeZoneInfo.Utc;
    }

    private static DateTime ConvertLocalMidnightToUtc(DateOnly date, TimeZoneInfo timeZone)
    {
        var localCandidate = date.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
        while (timeZone.IsInvalidTime(localCandidate))
        {
            localCandidate = localCandidate.AddMinutes(15);
        }

        if (timeZone.IsAmbiguousTime(localCandidate))
        {
            var earliestOffset = timeZone.GetAmbiguousTimeOffsets(localCandidate).Max();
            return new DateTimeOffset(localCandidate, earliestOffset).UtcDateTime;
        }

        return TimeZoneInfo.ConvertTimeToUtc(localCandidate, timeZone);
    }
}
