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

    public bool IsDueOnOrBefore(DateOnly studyDate)
        => State != KanjiProgressState.New && DueDate.HasValue && DueDate.Value <= studyDate;

    public int GetOverdueDays(DateOnly studyDate)
        => DueDate.HasValue && studyDate > DueDate.Value
            ? studyDate.DayNumber - DueDate.Value.DayNumber
            : 0;

    public void StartLearning(DateOnly studyDate)
    {
        if (State != KanjiProgressState.New)
        {
            return;
        }

        State = KanjiProgressState.Learning;
        DueDate ??= studyDate;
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

        if (!ReviewQuality.IsValid(rating))
        {
            throw new ArgumentOutOfRangeException(nameof(rating));
        }

        if (timeTakenMs is < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(timeTakenMs));
        }

        var prevEase = EaseFactor;
        var prevInterval = IntervalDays;
        var overdueDays = GetOverdueDays(studyDate);
        var nextEase = ReviewQuality.CalculateNextEaseFactor(prevEase, rating);

        if (ReviewQuality.IsRecall(rating))
        {
            Repetitions++;
            IntervalDays = Repetitions switch
            {
                1 => ReviewQuality.FirstRecallIntervalDays,
                2 => ReviewQuality.SecondRecallIntervalDays,
                _ => Math.Max(1, (int)Math.Round((prevInterval + overdueDays) * prevEase, MidpointRounding.AwayFromZero))
            };

            State = IntervalDays >= ReviewQuality.MasteredMinIntervalDays
                    && Repetitions >= ReviewQuality.MasteredMinRepetitions
                ? KanjiProgressState.Mastered
                : KanjiProgressState.Review;

            DueDate = studyDate.AddDays(IntervalDays);
        }
        else
        {
            LapseCount++;
            Repetitions = 0;
            IntervalDays = ReviewQuality.LapseIntervalDays;
            State = KanjiProgressState.Learning;
            IsLeech = IsLeech || LapseCount >= ReviewQuality.LeechLapseThreshold;
            DueDate = studyDate;
        }

        EaseFactor = nextEase;
        LastReviewedAt = reviewedAtUtc;

        return new ReviewLog(
            UserId,
            KanjiId,
            clientEventId,
            rating,
            prevEase,
            nextEase,
            prevInterval,
            IntervalDays,
            timeTakenMs,
            reviewedAtUtc);
    }
}
