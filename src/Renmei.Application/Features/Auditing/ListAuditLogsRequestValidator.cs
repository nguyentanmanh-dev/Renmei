using FluentValidation;

namespace Renmei.Application.Features.Auditing;

public sealed class ListAuditLogsRequestValidator : AbstractValidator<ListAuditLogsRequest>
{
    public ListAuditLogsRequestValidator()
    {
        RuleFor(x => x.Page)
            .GreaterThanOrEqualTo(1);

        RuleFor(x => x.PageSize)
            .InclusiveBetween(1, 100);

        RuleFor(x => x.EntityType)
            .MaximumLength(100)
            .When(x => x.EntityType is not null);
    }
}
