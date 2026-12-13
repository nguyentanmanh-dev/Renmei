namespace Renmei.Domain.Learning;

public class DailyQueue
{
    private DailyQueue() { }

    public DailyQueue(
        Guid userId,
        DateOnly date,
        int newCardsCount = 0,
        int reviewCardsCount = 0,
        int completedCount = 0)
    {
        if (userId == Guid.Empty)
        {
            throw new ArgumentException("UserId cannot be empty.", nameof(userId));
        }

        ValidateCounts(newCardsCount, reviewCardsCount, completedCount);

        Id = Guid.NewGuid();
        UserId = userId;
        Date = date;
        NewCardsCount = newCardsCount;
        ReviewCardsCount = reviewCardsCount;
        CompletedCount = completedCount;
    }

    public Guid Id { get; private set; }
    public Guid UserId { get; private set; }
    public DateOnly Date { get; private set; }
    public int NewCardsCount { get; private set; }
    public int ReviewCardsCount { get; private set; }
    public int CompletedCount { get; private set; }

    public int TotalRemainingCount => NewCardsCount + ReviewCardsCount;

    public void SyncCounts(int newCardsCount, int reviewCardsCount, int completedCount)
    {
        ValidateCounts(newCardsCount, reviewCardsCount, completedCount);

        NewCardsCount = newCardsCount;
        ReviewCardsCount = reviewCardsCount;
        CompletedCount = completedCount;
    }

    private static void ValidateCounts(int newCardsCount, int reviewCardsCount, int completedCount)
    {
        if (newCardsCount < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(newCardsCount), "NewCardsCount cannot be negative.");
        }

        if (reviewCardsCount < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(reviewCardsCount), "ReviewCardsCount cannot be negative.");
        }

        if (completedCount < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(completedCount), "CompletedCount cannot be negative.");
        }
    }
}
