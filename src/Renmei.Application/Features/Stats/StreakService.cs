using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Renmei.Application.Abstractions;
using Renmei.Application.Features.Learning;
using Renmei.Domain.Learning;
using Renmei.Domain.Users;

namespace Renmei.Application.Features.Stats;

public sealed class StreakService(
    IApplicationDbContext db,
    ICurrentUser currentUser,
    ILogger<StreakService> logger,
    TimeProvider? clock = null) : IStreakService
{
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;

    public async Task<StatsResult<StreakStatusDto>> GetStreakAsync(CancellationToken ct = default)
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

        var dto = await EvaluateAndSyncExistingStreakAsync(db, userId, todayStudyDate, logger, ct);
        return new(dto);
    }

    internal static async Task<StreakStatusDto> EvaluateAndSyncExistingStreakAsync(
        IApplicationDbContext db,
        Guid userId,
        DateOnly todayStudyDate,
        ILogger logger,
        CancellationToken ct)
    {
        var userStreak = await db.UserStreaks
            .FirstOrDefaultAsync(s => s.UserId == userId, ct);

        if (userStreak is null)
        {
            var initial = new UserStreak(userId).EvaluateAt(todayStudyDate);
            return ToDto(initial);
        }

        var previousStreak = userStreak.CurrentStreak;
        var snapshot = userStreak.EvaluateAt(todayStudyDate);

        if (userStreak.SyncNonPendingRollover(todayStudyDate))
        {
            await db.SaveChangesAsync(ct);

            if (previousStreak > 0 && userStreak.CurrentStreak == 0)
            {
                logger.LogInformation(
                    "Reset broken study streak from {PreviousStreak} to 0 on study date {StudyDate} for user {UserId}.",
                    previousStreak,
                    todayStudyDate,
                    userId);
            }
        }

        return ToDto(snapshot);
    }

    internal static StreakStatusDto ToDto(UserStreakSnapshot snapshot, bool? increasedNowOverride = null)
        => new(
            CurrentStreak: snapshot.CurrentStreak,
            LongestStreak: snapshot.LongestStreak,
            StreakFreezeCount: snapshot.StreakFreezeCount,
            LastStudyDate: snapshot.LastStudyDate,
            StreakIncreasedNow: increasedNowOverride ?? snapshot.StreakIncreasedNow);
}
