using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Renmei.Application.Abstractions;
using Renmei.Domain.Enums;
using Renmei.Domain.Learning;

namespace Renmei.Application.Features.Stats;

public sealed class StatsService(
    IApplicationDbContext db,
    ICurrentUser currentUser,
    ILogger<StatsService> logger,
    TimeProvider? clock = null) : IStatsService
{
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;

    public async Task<StatsResult<StatsSummaryDto>> GetSummaryAsync(CancellationToken ct = default)
    {
        if (currentUser.UserId is not { } userId || userId == Guid.Empty)
        {
            return new(default, StatsError.Unauthorized, "Authenticated user identity is required.");
        }

        var user = await db.Users
            .AsNoTracking()
            .FirstOrDefaultAsync(u => u.Id == userId, ct);

        if (user is null || !user.CanSignIn)
        {
            return new(default, StatsError.Unauthorized, "User account is inactive or not found.");
        }

        var nowUtc = StudyDateResolver.NormalizeToUtc(_clock.GetUtcNow());
        var todayStudyDate = StudyDateResolver.ResolveStudyDate(nowUtc, user.TimeZone);
        var (todayStartUtc, todayEndUtc) = StudyDateResolver.GetUtcDayRange(todayStudyDate, user.TimeZone);

        var window7dStartDate = todayStudyDate.AddDays(-(LearningStatsCalculator.RecallWindowDays - 1));
        var (window7dStartUtc, _) = StudyDateResolver.GetUtcDayRange(window7dStartDate, user.TimeZone);

        var recentLogs = await db.ReviewLogs
            .AsNoTracking()
            .Where(r => r.UserId == userId && r.ReviewedAt >= window7dStartUtc && r.ReviewedAt < todayEndUtc)
            .Select(r => new { r.Rating, r.ReviewedAt })
            .ToListAsync(ct);

        var totalReviews7d = recentLogs.Count;
        var recalled7d = recentLogs.Count(r => ReviewQuality.IsRecall(r.Rating));
        var reviewsToday = recentLogs.Count(r => r.ReviewedAt >= todayStartUtc && r.ReviewedAt < todayEndUtc);
        var recallRate7d = LearningStatsCalculator.CalculateRecallRate(recalled7d, totalReviews7d);

        var totalAllTime = await db.ReviewLogs
            .AsNoTracking()
            .CountAsync(r => r.UserId == userId, ct);

        var recalledAllTime = totalAllTime == 0
            ? 0
            : await db.ReviewLogs
                .AsNoTracking()
                .CountAsync(r => r.UserId == userId && r.Rating >= ReviewQuality.RecallThreshold, ct);

        var recallRateAllTime = LearningStatsCalculator.CalculateRecallRate(recalledAllTime, totalAllTime);

        var publishedTotalsByLevel = await db.Kanji
            .AsNoTracking()
            .Where(k => k.Status == KanjiStatus.Published)
            .GroupBy(k => k.JlptLevel)
            .Select(g => new { Level = g.Key, Total = g.Count() })
            .ToDictionaryAsync(x => x.Level, x => x.Total, ct);

        var userProgressRows = await db.UserKanjiProgress
            .AsNoTracking()
            .Where(p => p.UserId == userId && p.State != KanjiProgressState.New)
            .Join(
                db.Kanji.AsNoTracking().Where(k => k.Status == KanjiStatus.Published),
                p => p.KanjiId,
                k => k.Id,
                (p, k) => new KanjiProgressLevelSnapshot(
                    k.JlptLevel,
                    p.State,
                    p.LastReviewedAt,
                    p.Repetitions,
                    p.LapseCount))
            .ToListAsync(ct);

        var levelBreakdown = LearningStatsCalculator.BuildLevelBreakdown(publishedTotalsByLevel, userProgressRows);
        var byLevel = levelBreakdown
            .Select(x => new LevelProgressDto(
                Level: x.Level,
                Learned: x.Learned,
                Mastered: x.Mastered,
                Total: x.Total))
            .ToList();

        var learnedCount = byLevel.Sum(x => x.Learned);
        var masteredCount = byLevel.Sum(x => x.Mastered);

        var streakDto = await StreakService.EvaluateAndSyncExistingStreakAsync(
            db,
            userId,
            todayStudyDate,
            logger,
            ct);

        return new(new StatsSummaryDto(
            RecallRate7d: recallRate7d,
            LearnedCount: learnedCount,
            MasteredCount: masteredCount,
            ReviewsToday: reviewsToday,
            ByLevel: byLevel,
            Streak: streakDto,
            RecallRateAllTime: recallRateAllTime,
            TotalReviews7d: totalReviews7d));
    }
}
