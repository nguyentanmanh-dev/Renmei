using Renmei.Domain.Exceptions;

namespace Renmei.Domain.Placement;

public class PlacementAttemptAnswer
{
    private PlacementAttemptAnswer() { }

    public PlacementAttemptAnswer(
        Guid attemptId,
        int questionId,
        int? selectedOptionId,
        bool isCorrect,
        DateTime answeredAtUtc)
    {
        if (attemptId == Guid.Empty)
        {
            throw new ArgumentException("AttemptId cannot be empty.", nameof(attemptId));
        }

        if (questionId <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(questionId), "QuestionId must be greater than 0.");
        }

        if (selectedOptionId is <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(selectedOptionId), "SelectedOptionId must be greater than 0 when specified.");
        }

        if (selectedOptionId is null && isCorrect)
        {
            throw new DomainException(
                "placement-unanswered-cannot-be-correct",
                "An unanswered placement question cannot be marked as correct.");
        }

        Id = Guid.NewGuid();
        AttemptId = attemptId;
        QuestionId = questionId;
        SelectedOptionId = selectedOptionId;
        IsCorrect = isCorrect;
        AnsweredAt = answeredAtUtc;
    }

    public Guid Id { get; private set; }
    public Guid AttemptId { get; private set; }
    public int QuestionId { get; private set; }
    public int? SelectedOptionId { get; private set; }
    public bool IsCorrect { get; private set; }
    public DateTime AnsweredAt { get; private set; }
}
