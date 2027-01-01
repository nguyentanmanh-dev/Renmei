using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Renmei.Application.Abstractions;
using Renmei.Application.Features.Kanji;
using Renmei.Domain.Enums;
using Renmei.Domain.Learning;

namespace Renmei.Application.Features.Learning;

public sealed class DailyQueueService(
    IApplicationDbContext db,
    ICurrentUser currentUser,
    ILogger<DailyQueueService> logger,
    TimeProvider? clock = null,
    IValidator<StartLearningRequest>? startValidator = null) : IDailyQueueService
{
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly IValidator<StartLearningRequest> _startValidator = startValidator ?? new StartLearningRequestValidator();

    public async Task<LearningResult<DailyQueueDto>> StartLearningNewKanjiAsync(
        StartLearningRequest request,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var validation = await _startValidator.ValidateAsync(request, ct);
        if (!validation.IsValid)
        {
            return new(default, LearningError.InvalidInput, validation.Errors[0].ErrorMessage);
        }

        var requestedIds = request.KanjiIds is { Count: > 0 }
            ? request.KanjiIds.Distinct().ToList()
            : null;

        return await PopulateAndBuildQueueAsync(requestedIds, ct);
    }

    public Task<LearningResult<DailyQueueDto>> GetTodayQueueAsync(CancellationToken ct = default)
        => PopulateAndBuildQueueAsync(requestedIds: null, ct);

    private async Task<LearningResult<DailyQueueDto>> PopulateAndBuildQueueAsync(
        IReadOnlyList<int>? requestedIds,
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

        var effectiveLevel = user.EffectiveJlptLevel;

        if (requestedIds is not null)
        {
            var foundKanji = await db.Kanji
                .AsNoTracking()
                .Where(k => requestedIds.Contains(k.Id) && k.Status == KanjiStatus.Published)
                .Select(k => new { k.Id, k.JlptLevel })
                .ToListAsync(ct);

            if (foundKanji.Count != requestedIds.Count)
            {
                var foundSet = foundKanji.Select(k => k.Id).ToHashSet();
                var missingId = requestedIds.First(id => !foundSet.Contains(id));
                return new(default, LearningError.KanjiNotFound, $"Published Kanji '{missingId}' was not found.");
            }

            var kanjiLevelMap = foundKanji.ToDictionary(k => k.Id, k => k.JlptLevel);
            foreach (var id in requestedIds)
            {
                var jlptLevel = kanjiLevelMap[id];
                if (!user.IsKanjiLevelUnlocked(jlptLevel))
                {
                    return new(
                        default,
                        LearningError.KanjiLevelLocked,
                        $"Kanji '{id}' (JLPT N{jlptLevel}) is locked for user level N{effectiveLevel}.");
                }
            }
        }

        var nowUtc = StudyDateResolver.NormalizeToUtc(_clock.GetUtcNow());
        var todayStudyDate = StudyDateResolver.ResolveStudyDate(nowUtc, user.TimeZone);
        var (dayStartUtc, dayEndUtc) = StudyDateResolver.GetUtcDayRange(todayStudyDate, user.TimeZone);

        for (var attempt = 0; ; attempt++)
        {
            try
            {
                return await db.ExecuteInTransactionAsync(async token =>
                {
                    var (completedToday, firstReviewedTodayCount) = await GetTodayReviewStatsAsync(
                        userId,
                        dayStartUtc,
                        dayEndUtc,
                        token);

                    var (pendingNewCount, overdueCount, dueTodayReviewCount) = await GetCurrentDueBreakdownAsync(
                        userId,
                        todayStudyDate,
                        token);

                    var introducedTodayCount = pendingNewCount + firstReviewedTodayCount;
                    var hasChanges = false;

                    if (requestedIds is not null)
                    {
                        var remainingExplicitQuota = Math.Max(0, user.DailyNewCardGoal - introducedTodayCount);
                        var existingProgress = await db.UserKanjiProgress
                            .Where(p => p.UserId == userId && requestedIds.Contains(p.KanjiId))
                            .ToDictionaryAsync(p => p.KanjiId, token);

                        var newlyUnlockingIds = requestedIds
                            .Where(id => !existingProgress.TryGetValue(id, out var p) || p.State == KanjiProgressState.New)
                            .ToList();

                        if (newlyUnlockingIds.Count > remainingExplicitQuota)
                        {
                            return new LearningResult<DailyQueueDto>(
                                default,
                                LearningError.DailyGoalExceeded,
                                $"Requested {newlyUnlockingIds.Count} new Kanji cards, exceeding remaining daily quota of {remainingExplicitQuota} (daily goal: {user.DailyNewCardGoal}).");
                        }

                        foreach (var id in newlyUnlockingIds)
                        {
                            if (existingProgress.TryGetValue(id, out var existing))
                            {
                                existing.StartLearning(todayStudyDate);
                            }
                            else
                            {
                                var created = new UserKanjiProgress(userId, id);
                                created.StartLearning(todayStudyDate);
                                db.UserKanjiProgress.Add(created);
                            }
                        }

                        if (newlyUnlockingIds.Count > 0)
                        {
                            hasChanges = true;
                            logger.LogInformation(
                                "Unlocked {UnlockedCount} explicit new Kanji cards for user {UserId} at JLPT level N{JlptLevel}.",
                                newlyUnlockingIds.Count,
                                userId,
                                effectiveLevel);
                        }
                    }
                    else
                    {
                        var adjustedNewGoal = DailyQueuePolicy.CalculateAdjustedNewCardGoal(
                            user.DailyNewCardGoal,
                            overdueCount,
                            dueTodayReviewCount);

                        var reconciledPendingNew = await ReconcileUntouchedNewCardsForTodayAsync(
                            userId,
                            effectiveLevel,
                            todayStudyDate,
                            user.DailyNewCardGoal,
                            adjustedNewGoal,
                            firstReviewedTodayCount,
                            token);

                        if (reconciledPendingNew.HasChanges)
                        {
                            hasChanges = true;
                            pendingNewCount = reconciledPendingNew.RemainingPendingNewCount;
                            introducedTodayCount = pendingNewCount + firstReviewedTodayCount;
                        }

                        var remainingAutoQuota = Math.Max(0, adjustedNewGoal - introducedTodayCount);

                        if (remainingAutoQuota > 0)
                        {
                            var startedKanjiIds = await db.UserKanjiProgress
                                .AsNoTracking()
                                .Where(p => p.UserId == userId && p.State != KanjiProgressState.New)
                                .Select(p => p.KanjiId)
                                .ToListAsync(token);

                            var candidateIds = await db.Kanji
                                .AsNoTracking()
                                .Where(k => k.Status == KanjiStatus.Published
                                            && k.JlptLevel >= effectiveLevel
                                            && !startedKanjiIds.Contains(k.Id))
                                .OrderBy(k => k.JlptLevel == effectiveLevel ? 0 : 1)
                                .ThenByDescending(k => k.JlptLevel)
                                .ThenBy(k => k.Id)
                                .Take(remainingAutoQuota)
                                .Select(k => k.Id)
                                .ToListAsync(token);

                            if (candidateIds.Count > 0)
                            {
                                var existingNewRows = await db.UserKanjiProgress
                                    .Where(p => p.UserId == userId && candidateIds.Contains(p.KanjiId))
                                    .ToDictionaryAsync(p => p.KanjiId, token);

                                foreach (var id in candidateIds)
                                {
                                    if (existingNewRows.TryGetValue(id, out var existing))
                                    {
                                        existing.StartLearning(todayStudyDate);
                                    }
                                    else
                                    {
                                        var created = new UserKanjiProgress(userId, id);
                                        created.StartLearning(todayStudyDate);
                                        db.UserKanjiProgress.Add(created);
                                    }
                                }

                                hasChanges = true;
                                logger.LogInformation(
                                    "Auto-unlocked {UnlockedCount} new Kanji cards (adjustedGoal={AdjustedNewGoal}, overdue={OverdueCount}, dueToday={DueTodayCount}) for user {UserId} at JLPT level N{JlptLevel}.",
                                    candidateIds.Count,
                                    adjustedNewGoal,
                                    overdueCount,
                                    dueTodayReviewCount,
                                    userId,
                                    effectiveLevel);
                            }
                        }
                    }

                    if (hasChanges)
                    {
                        await db.SaveChangesAsync(token);
                    }

                    var queue = await BuildDailyQueueCoreAsync(
                        userId,
                        user.DailyNewCardGoal,
                        effectiveLevel,
                        todayStudyDate,
                        completedToday,
                        token);

                    await UpsertDailyQueueRecordAsync(
                        userId,
                        todayStudyDate,
                        queue.NewCardsCount,
                        queue.ReviewCardsCount,
                        queue.CompletedToday,
                        token);

                    return new LearningResult<DailyQueueDto>(queue);
                }, ct);
            }
            catch (DbUpdateException ex) when (attempt == 0 && IsUniqueConstraintViolation(ex))
            {
                db.ClearChangeTracker();
            }
        }
    }

    private async Task<(int PendingNewCount, int OverdueCount, int DueTodayReviewCount)> GetCurrentDueBreakdownAsync(
        Guid userId,
        DateOnly todayStudyDate,
        CancellationToken ct)
    {
        var dueList = await db.UserKanjiProgress
            .AsNoTracking()
            .Where(p => p.UserId == userId
                        && p.State != KanjiProgressState.New
                        && p.DueDate != null
                        && p.DueDate <= todayStudyDate)
            .Join(
                db.Kanji.AsNoTracking().Where(k => k.Status == KanjiStatus.Published),
                p => p.KanjiId,
                k => k.Id,
                (p, _) => p)
            .ToListAsync(ct);

        var pendingNew = 0;
        var overdue = 0;
        var dueTodayReview = 0;

        foreach (var progress in dueList)
        {
            switch (ClassifyQueueItemKind(progress, todayStudyDate))
            {
                case QueueItemKind.New:
                    pendingNew++;
                    break;
                case QueueItemKind.Overdue:
                    overdue++;
                    break;
                default:
                    dueTodayReview++;
                    break;
            }
        }

        return (pendingNew, overdue, dueTodayReview);
    }

    private async Task<(int CompletedToday, int FirstReviewedTodayCount)> GetTodayReviewStatsAsync(
        Guid userId,
        DateTime dayStartUtc,
        DateTime dayEndUtc,
        CancellationToken ct)
    {
        var todayReviewedKanjiIds = await db.ReviewLogs
            .AsNoTracking()
            .Where(r => r.UserId == userId && r.ReviewedAt >= dayStartUtc && r.ReviewedAt < dayEndUtc)
            .Select(r => r.KanjiId)
            .Distinct()
            .ToListAsync(ct);

        if (todayReviewedKanjiIds.Count == 0)
        {
            return (0, 0);
        }

        var previouslyReviewedCount = await db.ReviewLogs
            .AsNoTracking()
            .Where(r => r.UserId == userId
                        && todayReviewedKanjiIds.Contains(r.KanjiId)
                        && r.ReviewedAt < dayStartUtc)
            .Select(r => r.KanjiId)
            .Distinct()
            .CountAsync(ct);

        return (todayReviewedKanjiIds.Count, todayReviewedKanjiIds.Count - previouslyReviewedCount);
    }

    private async Task UpsertDailyQueueRecordAsync(
        Guid userId,
        DateOnly date,
        int newCardsCount,
        int reviewCardsCount,
        int completedCount,
        CancellationToken ct)
    {
        var record = await db.DailyQueues
            .FirstOrDefaultAsync(q => q.UserId == userId && q.Date == date, ct);

        if (record is null)
        {
            db.DailyQueues.Add(new DailyQueue(userId, date, newCardsCount, reviewCardsCount, completedCount));
            await db.SaveChangesAsync(ct);
            return;
        }

        if (record.NewCardsCount != newCardsCount
            || record.ReviewCardsCount != reviewCardsCount
            || record.CompletedCount != completedCount)
        {
            record.SyncCounts(newCardsCount, reviewCardsCount, completedCount);
            await db.SaveChangesAsync(ct);
        }
    }

    private async Task<DailyQueueDto> BuildDailyQueueCoreAsync(
        Guid userId,
        int dailyGoal,
        int effectiveLevel,
        DateOnly todayStudyDate,
        int completedToday,
        CancellationToken ct)
    {
        var dueProgressList = await db.UserKanjiProgress
            .AsNoTracking()
            .Where(p => p.UserId == userId
                        && p.State != KanjiProgressState.New
                        && p.DueDate != null
                        && p.DueDate <= todayStudyDate)
            .ToListAsync(ct);

        if (dueProgressList.Count == 0)
        {
            return new DailyQueueDto(
                Date: todayStudyDate,
                NewCardsCount: 0,
                ReviewCardsCount: 0,
                DailyGoal: dailyGoal,
                CompletedToday: completedToday,
                Items: []);
        }

        var dueKanjiIds = dueProgressList.Select(p => p.KanjiId).Distinct().ToList();
        var kanjiDetailsById = await db.Kanji
            .AsNoTracking()
            .Where(k => dueKanjiIds.Contains(k.Id) && k.Status == KanjiStatus.Published)
            .Select(k => new KanjiDetailDto(
                k.Id,
                k.Character,
                k.JlptLevel,
                k.StrokeCount,
                k.Radical,
                k.MnemonicVi,
                k.MnemonicImageUrl,
                k.StrokeOrderAnimationUrl,
                k.AudioUrl,
                k.Readings
                    .OrderBy(x => x.Id)
                    .Select(x => new ReadingDto(x.Type, x.Reading, x.Romaji))
                    .ToList(),
                k.Meanings
                    .OrderBy(m => m.SortOrder)
                    .ThenBy(m => m.Id)
                    .Select(m => new MeaningDto(m.Language, m.Type, m.Text))
                    .ToList(),
                k.ExampleWords
                    .OrderBy(e => e.SortOrder)
                    .ThenBy(e => e.Id)
                    .Select(e => new ExampleWordDto(e.Word, e.Reading, e.MeaningVi, e.SentenceJa))
                    .ToList(),
                KanjiProgressState.New))
            .ToDictionaryAsync(k => k.Id, ct);

        var entriesWithProgress = new List<(QueueItemDto Dto, UserKanjiProgress Progress)>(dueProgressList.Count);
        foreach (var progress in dueProgressList)
        {
            if (!kanjiDetailsById.TryGetValue(progress.KanjiId, out var detail))
            {
                continue;
            }

            var kind = ClassifyQueueItemKind(progress, todayStudyDate);
            var dto = new QueueItemDto(
                KanjiId: progress.KanjiId,
                Kind: kind,
                DueDate: progress.DueDate!.Value,
                Kanji: detail with { State = progress.State });

            entriesWithProgress.Add((dto, progress));
        }

        // Thứ tự ưu tiên chuẩn FR-004 AC-03: Chữ quên hoặc quá hạn (Overdue) -> Ôn đúng hạn (Review) -> Chữ mới (New)
        var orderedItems = DailyQueuePolicy
            .OrderByDailyPriority(
                entriesWithProgress,
                entry => new DailyQueueOrderingCandidate(
                    KanjiId: entry.Dto.KanjiId,
                    KanjiJlptLevel: entry.Dto.Kanji.JlptLevel,
                    State: entry.Progress.State,
                    DueDate: entry.Dto.DueDate,
                    LastReviewedAt: entry.Progress.LastReviewedAt,
                    IntervalDays: entry.Progress.IntervalDays,
                    Repetitions: entry.Progress.Repetitions,
                    LapseCount: entry.Progress.LapseCount),
                todayStudyDate,
                effectiveLevel)
            .Select(entry => entry.Dto)
            .ToList();

        var newCardsCount = orderedItems.Count(i => i.Kind == QueueItemKind.New);
        var reviewCardsCount = orderedItems.Count - newCardsCount;

        return new DailyQueueDto(
            Date: todayStudyDate,
            NewCardsCount: newCardsCount,
            ReviewCardsCount: reviewCardsCount,
            DailyGoal: dailyGoal,
            CompletedToday: completedToday,
            Items: orderedItems);
    }

    private async Task<(bool HasChanges, int RemainingPendingNewCount)> ReconcileUntouchedNewCardsForTodayAsync(
        Guid userId,
        int effectiveLevel,
        DateOnly todayStudyDate,
        int dailyNewCardGoal,
        int adjustedNewGoal,
        int firstReviewedTodayCount,
        CancellationToken ct)
    {
        var untouchedCards = await db.UserKanjiProgress
            .Where(p => p.UserId == userId
                        && p.State == KanjiProgressState.Learning
                        && p.LastReviewedAt == null
                        && p.Repetitions == 0
                        && p.LapseCount == 0
                        && p.DueDate != null
                        && p.DueDate <= todayStudyDate)
            .ToListAsync(ct);

        if (untouchedCards.Count == 0)
        {
            return (false, 0);
        }

        var untouchedKanjiIds = untouchedCards.Select(p => p.KanjiId).Distinct().ToList();
        var kanjiLevels = await db.Kanji
            .AsNoTracking()
            .Where(k => untouchedKanjiIds.Contains(k.Id) && k.Status == KanjiStatus.Published)
            .ToDictionaryAsync(k => k.Id, k => k.JlptLevel, ct);

        var maxByDailyGoal = Math.Max(0, dailyNewCardGoal - firstReviewedTodayCount);
        var maxByAdjustedGoal = Math.Max(0, adjustedNewGoal - firstReviewedTodayCount);

        var orderedTodayUntouched = untouchedCards
            .Where(p => p.DueDate == todayStudyDate
                        && kanjiLevels.TryGetValue(p.KanjiId, out var level)
                        && level >= effectiveLevel)
            .OrderBy(p => kanjiLevels[p.KanjiId] == effectiveLevel ? 0 : 1)
            .ThenByDescending(p => kanjiLevels[p.KanjiId])
            .ThenBy(p => p.KanjiId)
            .ToList();

        var orderedCarryOverUntouched = untouchedCards
            .Where(p => p.DueDate < todayStudyDate
                        && kanjiLevels.TryGetValue(p.KanjiId, out var level)
                        && level >= effectiveLevel)
            .OrderBy(p => kanjiLevels[p.KanjiId] == effectiveLevel ? 0 : 1)
            .ThenByDescending(p => kanjiLevels[p.KanjiId])
            .ThenBy(p => p.KanjiId)
            .ToList();

        var keptIds = new HashSet<int>();
        foreach (var card in orderedTodayUntouched.Take(maxByDailyGoal))
        {
            keptIds.Add(card.KanjiId);
        }

        var remainingCarryOverAllowance = Math.Max(0, maxByAdjustedGoal - keptIds.Count);
        var hasChanges = false;

        foreach (var card in orderedCarryOverUntouched.Take(remainingCarryOverAllowance))
        {
            keptIds.Add(card.KanjiId);
            card.RealignUntouchedNewCardDueDate(todayStudyDate);
            hasChanges = true;
        }

        var excessCards = untouchedCards
            .Where(p => !keptIds.Contains(p.KanjiId))
            .ToList();

        if (excessCards.Count > 0)
        {
            var reviewedEverIds = await db.ReviewLogs
                .AsNoTracking()
                .Where(r => r.UserId == userId && excessCards.Select(e => e.KanjiId).Contains(r.KanjiId))
                .Select(r => r.KanjiId)
                .Distinct()
                .ToListAsync(ct);

            var removable = excessCards
                .Where(p => !reviewedEverIds.Contains(p.KanjiId))
                .ToList();

            if (removable.Count > 0)
            {
                db.UserKanjiProgress.RemoveRange(removable);
                hasChanges = true;
            }
        }

        return (hasChanges, keptIds.Count);
    }

    internal static QueueItemKind ClassifyQueueItemKind(UserKanjiProgress progress, DateOnly todayStudyDate)
        => DailyQueuePolicy.ClassifyCard(progress, todayStudyDate) switch
        {
            DailyQueuePriorityGroup.New => QueueItemKind.New,
            DailyQueuePriorityGroup.Overdue => QueueItemKind.Overdue,
            _ => QueueItemKind.Review
        };

    private static bool IsUniqueConstraintViolation(DbUpdateException ex)
    {
        var message = ex.InnerException?.Message ?? ex.Message;
        return message.Contains("2601", StringComparison.Ordinal)
            || message.Contains("2627", StringComparison.Ordinal)
            || message.Contains("UNIQUE", StringComparison.OrdinalIgnoreCase);
    }
}
