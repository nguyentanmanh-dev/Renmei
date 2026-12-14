using FluentValidation;
using Renmei.Domain.Placement;

namespace Renmei.Application.Features.Placement;

public sealed class PlacementAnswerItemRequestValidator : AbstractValidator<PlacementAnswerItemRequest>
{
    public PlacementAnswerItemRequestValidator()
    {
        RuleFor(x => x.QuestionId)
            .GreaterThan(0)
            .WithMessage("QuestionId must be greater than 0.");

        RuleFor(x => x.OptionId)
            .GreaterThan(0)
            .WithMessage("OptionId must be greater than 0.");
    }
}

public sealed class PlacementSubmitRequestValidator : AbstractValidator<PlacementSubmitRequest>
{
    public PlacementSubmitRequestValidator()
    {
        RuleFor(x => x.Answers)
            .NotNull()
            .WithMessage("Answers collection is required.");

        When(x => x.Answers is not null, () =>
        {
            RuleFor(x => x.Answers!.Count)
                .LessThanOrEqualTo(PlacementPolicy.MaxFixedQuestions)
                .WithMessage($"Cannot submit more than {PlacementPolicy.MaxFixedQuestions} placement answers.");

            RuleForEach(x => x.Answers!)
                .NotNull()
                .WithMessage("Answer item cannot be null.")
                .SetValidator(new PlacementAnswerItemRequestValidator());

            RuleFor(x => x.Answers!)
                .Must(items =>
                {
                    var nonNull = items.Where(i => i is not null).ToList();
                    return nonNull.Select(i => i.QuestionId).Distinct().Count() == nonNull.Count;
                })
                .WithMessage("Duplicate QuestionId entries are not allowed in a single placement submission.");
        });
    }
}

public sealed class ChooseLevelRequestValidator : AbstractValidator<ChooseLevelRequest>
{
    public ChooseLevelRequestValidator()
    {
        RuleFor(x => x.Level)
            .InclusiveBetween(PlacementPolicy.MinJlptLevel, PlacementPolicy.MaxJlptLevel)
            .WithMessage($"Starting JLPT level must be between {PlacementPolicy.MinJlptLevel} (N1) and {PlacementPolicy.MaxJlptLevel} (N5).");
    }
}
