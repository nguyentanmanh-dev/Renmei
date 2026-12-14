using Renmei.Domain.Exceptions;

namespace Renmei.Domain.Placement;

public class PlacementAttempt
{
    private readonly List<PlacementAttemptAnswer> _answers = [];

    private PlacementAttempt() { }

    public PlacementAttempt(Guid userId, int totalQuestions, DateTime startedAtUtc)
    {
        if (userId == Guid.Empty)
        {
            throw new ArgumentException("UserId cannot be empty.", nameof(userId));
        }

        if (totalQuestions is < PlacementPolicy.MinFixedQuestions or > PlacementPolicy.MaxFixedQuestions)
        {
            throw new DomainException(
                "placement-invalid-question-count",
                $"Placement test must contain between {PlacementPolicy.MinFixedQuestions} and {PlacementPolicy.MaxFixedQuestions} fixed questions.");
        }

        Id = Guid.NewGuid();
        UserId = userId;
        Status = PlacementAttemptStatus.InProgress;
        TotalQuestions = totalQuestions;
        CorrectCount = 0;
        ScorePercentage = null;
        SuggestedLevel = null;
        StartedAt = startedAtUtc;
        CompletedAt = null;
    }

    public Guid Id { get; private set; }
    public Guid UserId { get; private set; }
    public PlacementAttemptStatus Status { get; private set; }
    public int TotalQuestions { get; private set; }
    public int CorrectCount { get; private set; }
    public double? ScorePercentage { get; private set; }
    public int? SuggestedLevel { get; private set; }
    public DateTime StartedAt { get; private set; }
    public DateTime? CompletedAt { get; private set; }

    public IReadOnlyCollection<PlacementAttemptAnswer> Answers => _answers;

    public void Complete(
        IReadOnlyList<PlacementAttemptAnswer> gradedAnswers,
        int correctCount,
        double scorePercentage,
        int suggestedLevel,
        DateTime completedAtUtc)
    {
        ArgumentNullException.ThrowIfNull(gradedAnswers);

        if (Status != PlacementAttemptStatus.InProgress)
        {
            throw new DomainException(
                "placement-attempt-not-in-progress",
                $"Cannot submit placement attempt in '{Status}' status.");
        }

        if (gradedAnswers.Count != TotalQuestions)
        {
            throw new DomainException(
                "placement-answer-count-mismatch",
                $"Expected {TotalQuestions} graded answer entries, but received {gradedAnswers.Count}.");
        }

        if (correctCount < 0 || correctCount > TotalQuestions)
        {
            throw new ArgumentOutOfRangeException(nameof(correctCount), "CorrectCount must be between 0 and TotalQuestions.");
        }

        if (scorePercentage is < 0.0 or > 100.0)
        {
            throw new ArgumentOutOfRangeException(nameof(scorePercentage), "ScorePercentage must be between 0 and 100.");
        }

        if (suggestedLevel is < PlacementPolicy.MinJlptLevel or > PlacementPolicy.MaxJlptLevel)
        {
            throw new DomainException(
                "placement-invalid-suggested-level",
                $"Suggested JLPT level must be between {PlacementPolicy.MinJlptLevel} (N1) and {PlacementPolicy.MaxJlptLevel} (N5).");
        }

        _answers.Clear();
        _answers.AddRange(gradedAnswers);

        CorrectCount = correctCount;
        ScorePercentage = Math.Round(scorePercentage, 2, MidpointRounding.AwayFromZero);
        SuggestedLevel = suggestedLevel;
        Status = PlacementAttemptStatus.Completed;
        CompletedAt = completedAtUtc;
    }

    public void Abandon(DateTime abandonedAtUtc)
    {
        if (Status == PlacementAttemptStatus.Abandoned)
        {
            return;
        }

        if (Status != PlacementAttemptStatus.InProgress)
        {
            throw new DomainException(
                "placement-attempt-not-in-progress",
                $"Cannot abandon placement attempt in '{Status}' status.");
        }

        Status = PlacementAttemptStatus.Abandoned;
        CompletedAt = abandonedAtUtc;
    }
}
