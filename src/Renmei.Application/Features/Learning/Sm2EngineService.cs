using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Renmei.Application.Abstractions;
using Renmei.Application.Features.Stats;
using Renmei.Domain.Enums;
using Renmei.Domain.Learning;
using Renmei.Domain.Users;

namespace Renmei.Application.Features.Learning;

public sealed class Sm2EngineService(
    IApplicationDbContext db,
    ICurrentUser currentUser,
    ILogger<Sm2EngineService> logger,
    TimeProvider? clock = null,
    IValidator<ReviewRequest>? reviewValidator = null,
    IValidator<ReviewBatchRequest>? batchValidator = null) : ISm2EngineService
{
    private static readonly SemaphoreSlim[] UserExecutionGates =
        Enumerable.Range(0, 64).Select(_ => new SemaphoreSlim(1, 1)).ToArray();

    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly IValidator<ReviewRequest> _reviewValidator = reviewValidator ?? new ReviewRequestValidator();
    private readonly IValidator<ReviewBatchRequest> _batchValidator = batchValidator ?? new ReviewBatchRequestValidator();

    public async Task<LearningResult<ReviewResultDto>> SubmitReviewAsync(ReviewRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var validation = await _reviewValidator.ValidateAsync(request, ct);
        if (!validation.IsValid)
        {
            return new(default, LearningError.InvalidInput, validation.Errors[0].ErrorMessage);
        }

        var execution = await ExecuteReviewsAsync([request], ct);
        return execution.IsSuccess
            ? new(execution.Value![0])
            : new(default, execution.Error, execution.Detail);
    }

    public async Task<LearningResult<ReviewBatchResultDto>> SubmitBatchAsync(ReviewBatchRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var validation = await _batchValidator.ValidateAsync(request, ct);
        if (!validation.IsValid)
        {
            return new(default, LearningError.InvalidInput, validation.Errors[0].ErrorMessage);
        }

        var execution = await ExecuteReviewsAsync(request.Reviews!, ct);
        return execution.IsSuccess
            ? new(new ReviewBatchResultDto(execution.Value!))
            : new(default, execution.Error, execution.Detail);
    }

    private async Task<LearningResult<IReadOnlyList<ReviewResultDto>>> ExecuteReviewsAsync(
        IReadOnlyList<ReviewRequest> reviews,
        CancellationToken ct)
    {
        if (currentUser.UserId is not { } userId || userId == Guid.Empty)
        {
            return new(default, LearningError.Unauthorized, "Authenticated user identity is required.");
        }

        var user = await db.Users
            .AsNoTracking()
            .FirstOrDefaultAsync(u => u.Id == userId, ct);

        if (user is null || !user.CanSignIn)
        {
            return new(default, LearningError.Unauthorized, "User account is inactive or not found.");
        }

        var eventToKanji = new Dictionary<Guid, int>(reviews.Count);
        foreach (var item in reviews)
        {
            if (eventToKanji.TryGetValue(item.ClientEventId, out var boundKanjiId) && boundKanjiId != item.KanjiId)
            {
                return new(
                    default,
                    LearningError.ClientEventConflict,
                    $"ClientEventId '{item.ClientEventId}' cannot be reused across different Kanji items.");
            }

            eventToKanji[item.ClientEventId] = item.KanjiId;
        }

        var distinctKanjiIds = reviews.Select(r => r.KanjiId).Distinct().ToList();
        var publishedKanjiIds = await db.Kanji
            .AsNoTracking()
            .Where(k => distinctKanjiIds.Contains(k.Id) && k.Status == KanjiStatus.Published)
            .Select(k => k.Id)
            .ToListAsync(ct);

        if (publishedKanjiIds.Count != distinctKanjiIds.Count)
        {
            var publishedSet = publishedKanjiIds.ToHashSet();
            var missingId = distinctKanjiIds.First(id => !publishedSet.Contains(id));
            return new(default, LearningError.KanjiNotFound, $"Published Kanji '{missingId}' was not found.");
        }

        var nowUtc = StudyDateResolver.NormalizeToUtc(_clock.GetUtcNow());
        var todayStudyDate = StudyDateResolver.ResolveStudyDate(nowUtc, user.TimeZone);
        var distinctEventIds = eventToKanji.Keys.ToList();
        var userGate = UserExecutionGates[(uint)userId.GetHashCode() % (uint)UserExecutionGates.Length];

        await userGate.WaitAsync(ct);
        try
        {
            for (var attempt = 0; ; attempt++)
            {
                var existingLogs = await db.ReviewLogs
                    .AsNoTracking()
                    .Where(r => distinctEventIds.Contains(r.ClientEventId))
                    .ToDictionaryAsync(r => r.ClientEventId, ct);

                foreach (var item in reviews)
                {
                    if (existingLogs.TryGetValue(item.ClientEventId, out var existingLog)
                        && !existingLog.MatchesContext(userId, item.KanjiId))
                    {
                        return new(
                            default,
                            LearningError.ClientEventConflict,
                            $"ClientEventId '{item.ClientEventId}' is already associated with another user or Kanji.");
                    }
                }

                try
                {
                    var results = await db.ExecuteInTransactionAsync(async token =>
                    {
                        var progressByKanji = await db.UserKanjiProgress
                            .Where(p => p.UserId == userId && distinctKanjiIds.Contains(p.KanjiId))
                            .ToDictionaryAsync(p => p.KanjiId, token);

                        var seenInCurrentBatch = new HashSet<Guid>();
                        var newReviewCount = 0;
                        var provisional = new List<(int KanjiId, KanjiProgressState State, int IntervalDays, double EaseFactor, DateOnly NextReviewDate, bool Duplicate, DateOnly? RecordedStudyDate)>(reviews.Count);

                        foreach (var item in reviews)
                        {
                            if (existingLogs.TryGetValue(item.ClientEventId, out var persistedLog)
                                || !seenInCurrentBatch.Add(item.ClientEventId))
                            {
                                logger.LogDebug(
                                    "Skipped duplicate SM-2 review event {ClientEventId} for user {UserId} kanji {KanjiId}.",
                                    item.ClientEventId,
                                    userId,
                                    item.KanjiId);

                                if (progressByKanji.TryGetValue(item.KanjiId, out var currentProgress))
                                {
                                    var dueDate = currentProgress.DueDate
                                        ?? ResolveFallbackDueDate(persistedLog, user.TimeZone, todayStudyDate);
                                    provisional.Add((
                                        item.KanjiId,
                                        currentProgress.State,
                                        currentProgress.IntervalDays,
                                        currentProgress.EaseFactor,
                                        dueDate,
                                        Duplicate: true,
                                        RecordedStudyDate: null));
                                }
                                else if (persistedLog is not null)
                                {
                                    var dueDate = ResolveFallbackDueDate(persistedLog, user.TimeZone, todayStudyDate);
                                    var state = ReviewQuality.IsRecall(persistedLog.Rating)
                                        ? Sm2Scheduler.ResolveRecallState(nextRepetitions: 1, persistedLog.NewInterval)
                                        : KanjiProgressState.Learning;
                                    provisional.Add((
                                        item.KanjiId,
                                        state,
                                        persistedLog.NewInterval,
                                        persistedLog.NewEase,
                                        dueDate,
                                        Duplicate: true,
                                        RecordedStudyDate: null));
                                }

                                continue;
                            }

                            if (!progressByKanji.TryGetValue(item.KanjiId, out var progress))
                            {
                                progress = new UserKanjiProgress(userId, item.KanjiId);
                                db.UserKanjiProgress.Add(progress);
                                progressByKanji[item.KanjiId] = progress;
                            }

                            var reviewedAtUtc = ResolveReviewedAtUtc(item.ReviewedAt, nowUtc);
                            var studyDate = StudyDateResolver.ResolveStudyDate(reviewedAtUtc, user.TimeZone);
                            var log = progress.RecordReview(
                                item.ClientEventId,
                                item.Rating,
                                item.TimeTakenMs,
                                studyDate,
                                reviewedAtUtc);

                            db.ReviewLogs.Add(log);
                            newReviewCount++;

                            logger.LogInformation(
                                "Recorded SM-2 review {ClientEventId} for user {UserId} kanji {KanjiId}: rating={Rating}, state={State}, intervalDays={IntervalDays}, easeFactor={EaseFactor}.",
                                item.ClientEventId,
                                userId,
                                item.KanjiId,
                                item.Rating,
                                progress.State,
                                progress.IntervalDays,
                                progress.EaseFactor);

                            provisional.Add((
                                item.KanjiId,
                                progress.State,
                                progress.IntervalDays,
                                progress.EaseFactor,
                                progress.DueDate!.Value,
                                Duplicate: false,
                                RecordedStudyDate: studyDate));
                        }

                        var userStreak = await db.UserStreaks
                            .FirstOrDefaultAsync(s => s.UserId == userId, token);
                        var increasedStudyDates = new HashSet<DateOnly>();

                        if (newReviewCount > 0)
                        {
                            if (userStreak is null)
                            {
                                userStreak = new UserStreak(userId);
                                db.UserStreaks.Add(userStreak);
                            }

                            var orderedNewStudyDates = provisional
                                .Where(p => !p.Duplicate && p.RecordedStudyDate.HasValue)
                                .Select(p => p.RecordedStudyDate!.Value)
                                .Distinct()
                                .OrderBy(d => d)
                                .ToList();

                            foreach (var recordedDate in orderedNewStudyDates)
                            {
                                var stepSnapshot = userStreak.RecordStudyActivity(recordedDate);
                                if (stepSnapshot.StreakIncreasedNow)
                                {
                                    increasedStudyDates.Add(recordedDate);
                                }
                            }

                            userStreak.SyncNonPendingRollover(todayStudyDate);
                            await db.SaveChangesAsync(token);
                        }

                        var effectiveStreak = (userStreak ?? new UserStreak(userId)).EvaluateAt(todayStudyDate);

                        var dueCards = await db.UserKanjiProgress
                            .AsNoTracking()
                            .Where(
                                p => p.UserId == userId
                                     && p.State != KanjiProgressState.New
                                     && p.DueDate != null
                                     && p.DueDate <= todayStudyDate)
                            .Join(
                                db.Kanji.AsNoTracking().Where(k => k.Status == KanjiStatus.Published),
                                p => p.KanjiId,
                                k => k.Id,
                                (p, _) => p)
                            .ToListAsync(token);

                        var remainingNew = dueCards.Count(p => DailyQueueService.ClassifyQueueItemKind(p, todayStudyDate) == QueueItemKind.New);
                        var remainingReview = dueCards.Count - remainingNew;

                        if (newReviewCount > 0)
                        {
                            var existingDailyQueue = await db.DailyQueues
                                .FirstOrDefaultAsync(q => q.UserId == userId && q.Date == todayStudyDate, token);

                            if (existingDailyQueue is not null)
                            {
                                var (dayStartUtc, dayEndUtc) = StudyDateResolver.GetUtcDayRange(todayStudyDate, user.TimeZone);
                                var completedToday = await db.ReviewLogs
                                    .AsNoTracking()
                                    .Where(r => r.UserId == userId && r.ReviewedAt >= dayStartUtc && r.ReviewedAt < dayEndUtc)
                                    .Select(r => r.KanjiId)
                                    .Distinct()
                                    .CountAsync(token);

                                existingDailyQueue.SyncCounts(remainingNew, remainingReview, completedToday);
                                await db.SaveChangesAsync(token);
                            }
                        }

                        var emittedIncreaseDates = new HashSet<DateOnly>();
                        return (IReadOnlyList<ReviewResultDto>)provisional
                            .Select(r =>
                            {
                                var increasedNow = !r.Duplicate
                                                   && effectiveStreak.CurrentStreak > 0
                                                   && r.RecordedStudyDate is { } recordedDate
                                                   && increasedStudyDates.Contains(recordedDate)
                                                   && emittedIncreaseDates.Add(recordedDate);

                                return new ReviewResultDto(
                                    KanjiId: r.KanjiId,
                                    State: r.State,
                                    IntervalDays: r.IntervalDays,
                                    EaseFactor: r.EaseFactor,
                                    NextReviewDate: r.NextReviewDate,
                                    Duplicate: r.Duplicate,
                                    Streak: StreakService.ToDto(effectiveStreak, increasedNow),
                                    RemainingNew: remainingNew,
                                    RemainingReview: remainingReview);
                            })
                            .ToList();
                    }, ct);

                    return new(results);
                }
                catch (DbUpdateException ex) when (attempt < 3 && IsUniqueConstraintViolation(ex))
                {
                    db.ClearChangeTracker();
                }
                catch (ArgumentException ex) when (attempt < 3 && ex.Message.Contains("same key", StringComparison.OrdinalIgnoreCase))
                {
                    db.ClearChangeTracker();
                }
            }
        }
        finally
        {
            userGate.Release();
        }
    }

    private static DateTime ResolveReviewedAtUtc(DateTimeOffset? requestedReviewedAt, DateTime serverNowUtc)
    {
        var normalizedServerNowUtc = StudyDateResolver.NormalizeToUtc(serverNowUtc);
        if (requestedReviewedAt is not { } timestamp)
        {
            return normalizedServerNowUtc;
        }

        var clientUtc = StudyDateResolver.NormalizeToUtc(timestamp);
        return clientUtc > normalizedServerNowUtc ? normalizedServerNowUtc : clientUtc;
    }

    private static DateOnly ResolveFallbackDueDate(ReviewLog? persistedLog, string? timeZoneId, DateOnly defaultDate)
    {
        if (persistedLog is null)
        {
            return defaultDate;
        }

        return StudyDateResolver.CalculateDueDateFromUtc(
            persistedLog.ReviewedAt,
            persistedLog.NewInterval,
            ReviewQuality.IsRecall(persistedLog.Rating),
            timeZoneId);
    }

    private static bool IsUniqueConstraintViolation(DbUpdateException ex)
    {
        var message = ex.InnerException?.Message ?? ex.Message;
        return message.Contains("2601", StringComparison.Ordinal)
            || message.Contains("2627", StringComparison.Ordinal)
            || message.Contains("UNIQUE", StringComparison.OrdinalIgnoreCase);
    }
}
