using FluentValidation;
using Renmei.Domain.Learning;

namespace Renmei.Application.Features.Learning;

public sealed class StartLearningRequestValidator : AbstractValidator<StartLearningRequest>
{
    public const int MaxRequestedCards = 100;

    public StartLearningRequestValidator()
    {
        When(x => x.KanjiIds is not null, () =>
        {
            RuleFor(x => x.KanjiIds!)
                .Must(ids => ids.Count <= MaxRequestedCards)
                .WithMessage($"Cannot request more than {MaxRequestedCards} Kanji items at once.");

            RuleForEach(x => x.KanjiIds!)
                .GreaterThan(0)
                .WithMessage("Each KanjiId must be greater than 0.");
        });
    }
}

public sealed class ReviewRequestValidator : AbstractValidator<ReviewRequest>
{
    public ReviewRequestValidator()
    {
        RuleFor(x => x.ClientEventId)
            .NotEmpty()
            .WithMessage("ClientEventId is required and cannot be empty.");

        RuleFor(x => x.KanjiId)
            .GreaterThan(0)
            .WithMessage("KanjiId must be greater than 0.");

        RuleFor(x => x.Rating)
            .InclusiveBetween(ReviewQuality.Min, ReviewQuality.Max)
            .WithMessage($"Rating must be between {ReviewQuality.Min} and {ReviewQuality.Max}.");

        RuleFor(x => x.TimeTakenMs)
            .GreaterThanOrEqualTo(0)
            .When(x => x.TimeTakenMs.HasValue)
            .WithMessage("TimeTakenMs cannot be negative.");
    }
}

public sealed class ReviewBatchRequestValidator : AbstractValidator<ReviewBatchRequest>
{
    public const int MaxBatchSize = 500;

    public ReviewBatchRequestValidator()
    {
        RuleFor(x => x.Reviews)
            .Cascade(CascadeMode.Stop)
            .NotNull()
            .WithMessage("Reviews list is required.")
            .Must(r => r!.Count > 0)
            .WithMessage("At least one review item is required.")
            .Must(r => r!.Count <= MaxBatchSize)
            .WithMessage($"Batch cannot exceed {MaxBatchSize} review items.")
            .Must(r => r!.All(item => item is not null))
            .WithMessage("Review items cannot contain null elements.");

        When(x => x.Reviews is { Count: > 0 } && x.Reviews.All(item => item is not null), () =>
        {
            RuleForEach(x => x.Reviews!)
                .SetValidator(new ReviewRequestValidator());
        });
    }
}
