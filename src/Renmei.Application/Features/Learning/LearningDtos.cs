using System.Text.Json.Serialization;
using Renmei.Application.Features.Kanji;
using Renmei.Domain.Learning;

namespace Renmei.Application.Features.Learning;

public enum LearningError
{
    Unauthorized,
    InvalidInput,
    KanjiNotFound,
    ClientEventConflict,
    KanjiLevelLocked,
    DailyGoalExceeded
}

public sealed record LearningResult<T>(T? Value, LearningError? Error = null, string? Detail = null)
{
    public bool IsSuccess => Error is null;
}

public enum QueueItemKind
{
    Overdue,
    Review,
    New
}

public sealed record StartLearningRequest(
    IReadOnlyList<int>? KanjiIds = null);

public sealed record QueueItemDto(
    int KanjiId,
    QueueItemKind Kind,
    DateOnly DueDate,
    KanjiDetailDto Kanji);

public sealed record DailyQueueDto(
    DateOnly Date,
    int NewCardsCount,
    int ReviewCardsCount,
    int DailyGoal,
    int CompletedToday,
    IReadOnlyList<QueueItemDto> Items);

public sealed record StreakStatusDto(
    int CurrentStreak,
    int LongestStreak,
    int StreakFreezeCount,
    DateOnly? LastStudyDate,
    bool StreakIncreasedNow);

public sealed record ReviewRequest(
    Guid ClientEventId,
    int KanjiId,
    [property: JsonRequired] int Rating,
    int? TimeTakenMs = null,
    DateTimeOffset? ReviewedAt = null);

public sealed record ReviewBatchRequest(
    IReadOnlyList<ReviewRequest>? Reviews);

public sealed record ReviewResultDto(
    int KanjiId,
    KanjiProgressState State,
    int IntervalDays,
    double EaseFactor,
    DateOnly NextReviewDate,
    bool Duplicate = false,
    StreakStatusDto? Streak = null,
    int RemainingNew = 0,
    int RemainingReview = 0);

public sealed record ReviewBatchResultDto(
    IReadOnlyList<ReviewResultDto> Results);
