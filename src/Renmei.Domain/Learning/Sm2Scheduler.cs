namespace Renmei.Domain.Learning;

public readonly record struct Sm2StateSnapshot(
    double EaseFactor,
    int IntervalDays,
    int Repetitions,
    int LapseCount,
    DateOnly? DueDate,
    KanjiProgressState State,
    bool IsLeech)
{
    public static Sm2StateSnapshot Initial => new(
        ReviewQuality.DefaultEaseFactor,
        IntervalDays: 0,
        Repetitions: 0,
        LapseCount: 0,
        DueDate: null,
        State: KanjiProgressState.New,
        IsLeech: false);
}

public readonly record struct Sm2ReviewOutcome(
    double PreviousEaseFactor,
    double NextEaseFactor,
    int PreviousIntervalDays,
    int NextIntervalDays,
    int PreviousRepetitions,
    int NextRepetitions,
    int NextLapseCount,
    int OverdueDays,
    DateOnly NextDueDate,
    KanjiProgressState NextState,
    bool IsLeech,
    bool IsRecall);

public static class Sm2Scheduler
{
    private static readonly int[] UiButtons =
    [
        ReviewQuality.ButtonForgot,
        ReviewQuality.ButtonHard,
        ReviewQuality.ButtonGood,
        ReviewQuality.ButtonEasy
    ];

    public static int CalculateOverdueDays(DateOnly? dueDate, DateOnly studyDate)
        => dueDate.HasValue && studyDate > dueDate.Value
            ? studyDate.DayNumber - dueDate.Value.DayNumber
            : 0;

    public static int CalculateRecallIntervalDays(
        int nextRepetitions,
        int previousIntervalDays,
        int overdueDays,
        double previousEaseFactor)
    {
        if (nextRepetitions <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(nextRepetitions), "Next repetitions must be at least 1.");
        }

        if (previousIntervalDays < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(previousIntervalDays), "Previous interval cannot be negative.");
        }

        if (overdueDays < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(overdueDays), "Overdue days cannot be negative.");
        }

        if (double.IsNaN(previousEaseFactor) || double.IsInfinity(previousEaseFactor) || previousEaseFactor < ReviewQuality.MinEaseFactor)
        {
            throw new ArgumentOutOfRangeException(
                nameof(previousEaseFactor),
                $"EaseFactor must be at least {ReviewQuality.MinEaseFactor}.");
        }

        return nextRepetitions switch
        {
            1 => ReviewQuality.FirstRecallIntervalDays,
            2 => ReviewQuality.SecondRecallIntervalDays,
            _ => ComputeScaledIntervalDays(previousIntervalDays, overdueDays, previousEaseFactor)
        };
    }

    public static KanjiProgressState ResolveRecallState(int nextRepetitions, int nextIntervalDays)
    {
        if (nextRepetitions >= ReviewQuality.MasteredMinRepetitions
            && nextIntervalDays >= ReviewQuality.MasteredMinIntervalDays)
        {
            return KanjiProgressState.Mastered;
        }

        return nextRepetitions >= 2
            ? KanjiProgressState.Review
            : KanjiProgressState.Learning;
    }

    public static Sm2ReviewOutcome Evaluate(Sm2StateSnapshot current, int rating, DateOnly studyDate)
    {
        ValidateSnapshot(current);

        if (!ReviewQuality.IsValid(rating))
        {
            throw new ArgumentOutOfRangeException(nameof(rating), $"Rating must be between {ReviewQuality.Min} and {ReviewQuality.Max}.");
        }

        var prevEase = current.EaseFactor;
        var prevInterval = current.IntervalDays;
        var prevRepetitions = current.Repetitions;
        var overdueDays = CalculateOverdueDays(current.DueDate, studyDate);
        var nextEase = ReviewQuality.CalculateNextEaseFactor(prevEase, rating);
        var isRecall = ReviewQuality.IsRecall(rating);

        if (isRecall)
        {
            var nextRepetitions = prevRepetitions + 1;
            var nextInterval = CalculateRecallIntervalDays(nextRepetitions, prevInterval, overdueDays, prevEase);
            var nextState = ResolveRecallState(nextRepetitions, nextInterval);
            var nextDueDate = AddDaysClamped(studyDate, nextInterval);

            return new Sm2ReviewOutcome(
                PreviousEaseFactor: prevEase,
                NextEaseFactor: nextEase,
                PreviousIntervalDays: prevInterval,
                NextIntervalDays: nextInterval,
                PreviousRepetitions: prevRepetitions,
                NextRepetitions: nextRepetitions,
                NextLapseCount: current.LapseCount,
                OverdueDays: overdueDays,
                NextDueDate: nextDueDate,
                NextState: nextState,
                IsLeech: current.IsLeech,
                IsRecall: true);
        }

        var nextLapseCount = current.LapseCount + 1;
        var isLeech = current.IsLeech || nextLapseCount >= ReviewQuality.LeechLapseThreshold;

        return new Sm2ReviewOutcome(
            PreviousEaseFactor: prevEase,
            NextEaseFactor: nextEase,
            PreviousIntervalDays: prevInterval,
            NextIntervalDays: ReviewQuality.LapseIntervalDays,
            PreviousRepetitions: prevRepetitions,
            NextRepetitions: 0,
            NextLapseCount: nextLapseCount,
            OverdueDays: overdueDays,
            NextDueDate: studyDate,
            NextState: KanjiProgressState.Learning,
            IsLeech: isLeech,
            IsRecall: false);
    }

    public static IReadOnlyDictionary<int, Sm2ReviewOutcome> PreviewButtons(Sm2StateSnapshot current, DateOnly studyDate)
    {
        ValidateSnapshot(current);

        var previews = new Dictionary<int, Sm2ReviewOutcome>(UiButtons.Length);
        foreach (var buttonRating in UiButtons)
        {
            previews[buttonRating] = Evaluate(current, buttonRating, studyDate);
        }

        return previews;
    }

    private static int ComputeScaledIntervalDays(int previousIntervalDays, int overdueDays, double previousEaseFactor)
    {
        var effectiveDays = (double)previousIntervalDays + overdueDays;
        var scaled = Math.Round(effectiveDays * previousEaseFactor, MidpointRounding.AwayFromZero);
        if (scaled >= ReviewQuality.MaxIntervalDays)
        {
            return ReviewQuality.MaxIntervalDays;
        }

        return Math.Max(ReviewQuality.FirstRecallIntervalDays, (int)scaled);
    }

    private static DateOnly AddDaysClamped(DateOnly studyDate, int daysToAdd)
    {
        var maxAddableDays = DateOnly.MaxValue.DayNumber - studyDate.DayNumber;
        return studyDate.AddDays(Math.Min(daysToAdd, maxAddableDays));
    }

    private static void ValidateSnapshot(Sm2StateSnapshot snapshot)
    {
        if (double.IsNaN(snapshot.EaseFactor) || double.IsInfinity(snapshot.EaseFactor) || snapshot.EaseFactor < ReviewQuality.MinEaseFactor)
        {
            throw new ArgumentOutOfRangeException(
                nameof(snapshot),
                $"Snapshot EaseFactor must be at least {ReviewQuality.MinEaseFactor}.");
        }

        if (snapshot.IntervalDays < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(snapshot), "Snapshot IntervalDays cannot be negative.");
        }

        if (snapshot.Repetitions < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(snapshot), "Snapshot Repetitions cannot be negative.");
        }

        if (snapshot.LapseCount < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(snapshot), "Snapshot LapseCount cannot be negative.");
        }
    }
}
