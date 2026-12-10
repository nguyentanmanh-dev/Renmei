namespace Renmei.Domain.Learning;

public class ReviewLog
{
    private ReviewLog() { }

    public ReviewLog(
        Guid userId,
        int kanjiId,
        Guid clientEventId,
        int rating,
        double prevEase,
        double newEase,
        int prevInterval,
        int newInterval,
        int? timeTakenMs,
        DateTime reviewedAtUtc)
    {
        if (userId == Guid.Empty)
        {
            throw new ArgumentException("UserId cannot be empty.", nameof(userId));
        }

        if (kanjiId <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(kanjiId), "KanjiId must be greater than 0.");
        }

        if (clientEventId == Guid.Empty)
        {
            throw new ArgumentException("ClientEventId cannot be empty.", nameof(clientEventId));
        }

        if (!ReviewQuality.IsValid(rating))
        {
            throw new ArgumentOutOfRangeException(nameof(rating));
        }

        if (double.IsNaN(prevEase) || double.IsInfinity(prevEase) || prevEase < ReviewQuality.MinEaseFactor)
        {
            throw new ArgumentOutOfRangeException(nameof(prevEase), $"PrevEase must be at least {ReviewQuality.MinEaseFactor}.");
        }

        if (double.IsNaN(newEase) || double.IsInfinity(newEase) || newEase < ReviewQuality.MinEaseFactor)
        {
            throw new ArgumentOutOfRangeException(nameof(newEase), $"NewEase must be at least {ReviewQuality.MinEaseFactor}.");
        }

        if (prevInterval < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(prevInterval));
        }

        if (newInterval < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(newInterval));
        }

        if (timeTakenMs is < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(timeTakenMs));
        }

        UserId = userId;
        KanjiId = kanjiId;
        ClientEventId = clientEventId;
        Rating = rating;
        PrevEase = prevEase;
        NewEase = newEase;
        PrevInterval = prevInterval;
        NewInterval = newInterval;
        TimeTakenMs = timeTakenMs;
        ReviewedAt = reviewedAtUtc.Kind == DateTimeKind.Local
            ? reviewedAtUtc.ToUniversalTime()
            : DateTime.SpecifyKind(reviewedAtUtc, DateTimeKind.Utc);
    }

    public long Id { get; private set; }
    public Guid UserId { get; private set; }
    public int KanjiId { get; private set; }
    public Guid ClientEventId { get; private set; }
    public int Rating { get; private set; }
    public double PrevEase { get; private set; }
    public double NewEase { get; private set; }
    public int PrevInterval { get; private set; }
    public int NewInterval { get; private set; }
    public int? TimeTakenMs { get; private set; }
    public DateTime ReviewedAt { get; private set; }

    public bool MatchesContext(Guid userId, int kanjiId)
        => UserId == userId && KanjiId == kanjiId;
}
