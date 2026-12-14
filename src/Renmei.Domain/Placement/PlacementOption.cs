using Renmei.Domain.Exceptions;

namespace Renmei.Domain.Placement;

public class PlacementOption
{
    private PlacementOption() { }

    public PlacementOption(int questionId, string optionText, bool isCorrect)
    {
        if (questionId < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(questionId), "QuestionId cannot be negative.");
        }

        if (string.IsNullOrWhiteSpace(optionText))
        {
            throw new DomainException("placement-option-empty", "Placement option text is required.");
        }

        QuestionId = questionId;
        OptionText = optionText.Trim();
        IsCorrect = isCorrect;
    }

    public int Id { get; private set; }
    public int QuestionId { get; private set; }
    public string OptionText { get; private set; } = null!;
    public bool IsCorrect { get; private set; }
}
