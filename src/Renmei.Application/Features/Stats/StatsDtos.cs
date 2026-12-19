using Renmei.Application.Features.Learning;

namespace Renmei.Application.Features.Stats;

public enum StatsError
{
    Unauthorized,
    InvalidInput
}

public sealed record StatsResult<T>(
    T? Value,
    StatsError? Error = null,
    string? Detail = null)
{
    public bool IsSuccess => Error is null;
}

public sealed record LevelProgressDto(
    int Level,
    int Learned,
    int Mastered,
    int Total);

public sealed record StatsSummaryDto(
    double RecallRate7d,
    int LearnedCount,
    int MasteredCount,
    int ReviewsToday,
    IReadOnlyList<LevelProgressDto> ByLevel,
    StreakStatusDto Streak,
    double RecallRateAllTime = 0,
    int TotalReviews7d = 0);
