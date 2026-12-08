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
}
