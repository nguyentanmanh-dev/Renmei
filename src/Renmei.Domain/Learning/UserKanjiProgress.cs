namespace Renmei.Domain.Learning;

public class UserKanjiProgress
{
    private UserKanjiProgress() { }

    public UserKanjiProgress(Guid userId, int kanjiId)
    {
        if (userId == Guid.Empty)
        {
            throw new ArgumentException("UserId cannot be empty.", nameof(userId));
        }

        if (kanjiId <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(kanjiId), "KanjiId must be greater than 0.");
        }

        UserId = userId;
        KanjiId = kanjiId;
        EaseFactor = ReviewQuality.DefaultEaseFactor;
        IntervalDays = 0;
        Repetitions = 0;
        LapseCount = 0;
        State = KanjiProgressState.New;
        IsLeech = false;
    }

    public Guid UserId { get; private set; }
    public int KanjiId { get; private set; }
    public double EaseFactor { get; private set; }
    public int IntervalDays { get; private set; }
    public int Repetitions { get; private set; }
    public int LapseCount { get; private set; }
    public DateOnly? DueDate { get; private set; }
    public DateTime? LastReviewedAt { get; private set; }
    public KanjiProgressState State { get; private set; }
    public bool IsLeech { get; private set; }

    public Sm2StateSnapshot ToSnapshot()
        => new(EaseFactor, IntervalDays, Repetitions, LapseCount, DueDate, State, IsLeech);

    public bool IsDueOnOrBefore(DateOnly studyDate)
        => State != KanjiProgressState.New && DueDate.HasValue && DueDate.Value <= studyDate;

    public int GetOverdueDays(DateOnly studyDate)
        => Sm2Scheduler.CalculateOverdueDays(DueDate, studyDate);

    public Sm2ReviewOutcome PreviewReview(int rating, DateOnly studyDate)
        => Sm2Scheduler.Evaluate(ToSnapshot(), rating, studyDate);

    public IReadOnlyDictionary<int, Sm2ReviewOutcome> PreviewButtonOutcomes(DateOnly studyDate)
        => Sm2Scheduler.PreviewButtons(ToSnapshot(), studyDate);

    public void StartLearning(DateOnly studyDate)
    {
        if (State != KanjiProgressState.New)
        {
            return;
        }

        State = KanjiProgressState.Learning;
        DueDate ??= studyDate;
    }

    /// <summary>
    /// Khi người dùng đổi múi giờ (TimeZone), chỉ căn chỉnh lại DueDate cho các thẻ mới mở khóa chưa từng ôn tập
    /// (LastReviewedAt == null, Repetitions == 0, LapseCount == 0), giữ nguyên tuyệt đối lịch của mọi thẻ đã có lịch sử ôn SM-2.
    /// </summary>
    public void RealignUntouchedNewCardDueDate(DateOnly localStudyDate)
    {
        if (State == KanjiProgressState.Learning
            && LastReviewedAt is null
            && Repetitions == 0
            && LapseCount == 0)
        {
            DueDate = localStudyDate;
        }
    }

    public ReviewLog RecordReview(
        Guid clientEventId,
        int rating,
        int? timeTakenMs,
        DateTime reviewedAtUtc,
        string? userTimeZoneId = null)
    {
        var studyDate = StudyDateResolver.ResolveStudyDate(reviewedAtUtc, userTimeZoneId);
        return RecordReview(clientEventId, rating, timeTakenMs, studyDate, reviewedAtUtc);
    }

    public ReviewLog RecordReview(
        Guid clientEventId,
        int rating,
        int? timeTakenMs,
        DateOnly studyDate,
        DateTime reviewedAtUtc)
    {
        if (clientEventId == Guid.Empty)
        {
            throw new ArgumentException("ClientEventId cannot be empty.", nameof(clientEventId));
        }

        if (timeTakenMs is < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(timeTakenMs));
        }

        var normalizedReviewedAtUtc = reviewedAtUtc.Kind == DateTimeKind.Local
            ? reviewedAtUtc.ToUniversalTime()
            : DateTime.SpecifyKind(reviewedAtUtc, DateTimeKind.Utc);

        var outcome = Sm2Scheduler.Evaluate(ToSnapshot(), rating, studyDate);

        EaseFactor = outcome.NextEaseFactor;
        IntervalDays = outcome.NextIntervalDays;
        Repetitions = outcome.NextRepetitions;
        LapseCount = outcome.NextLapseCount;
        DueDate = outcome.NextDueDate;
        State = outcome.NextState;
        IsLeech = outcome.IsLeech;
        LastReviewedAt = LastReviewedAt.HasValue && LastReviewedAt.Value > normalizedReviewedAtUtc
            ? LastReviewedAt.Value
            : normalizedReviewedAtUtc;

        return new ReviewLog(
            UserId,
            KanjiId,
            clientEventId,
            rating,
            outcome.PreviousEaseFactor,
            outcome.NextEaseFactor,
            outcome.PreviousIntervalDays,
            outcome.NextIntervalDays,
            timeTakenMs,
            normalizedReviewedAtUtc);
    }
}
