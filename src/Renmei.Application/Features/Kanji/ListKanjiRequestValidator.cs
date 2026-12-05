using FluentValidation;

namespace Renmei.Application.Features.Kanji;

public sealed class ListKanjiRequestValidator : AbstractValidator<ListKanjiRequest>
{
    public ListKanjiRequestValidator()
    {
        RuleFor(x => x.Page)
            .GreaterThanOrEqualTo(1);

        RuleFor(x => x.PageSize)
            .InclusiveBetween(1, 100);

        RuleFor(x => x.Level)
            .InclusiveBetween(1, 5)
            .When(x => x.Level.HasValue);

        RuleFor(x => x.Q)
            .MaximumLength(50)
            .When(x => x.Q is not null);
    }
}
