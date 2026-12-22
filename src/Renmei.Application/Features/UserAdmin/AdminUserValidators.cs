using FluentValidation;
using Renmei.Domain.Enums;
using Renmei.Domain.Users;

namespace Renmei.Application.Features.UserAdmin;

public sealed class ListAdminUsersRequestValidator : AbstractValidator<ListAdminUsersRequest>
{
    private static readonly HashSet<string> SupportedRoles = new(StringComparer.OrdinalIgnoreCase)
    {
        RoleNames.User,
        RoleNames.Editor,
        RoleNames.Admin
    };

    public ListAdminUsersRequestValidator()
    {
        RuleFor(x => x.Page)
            .GreaterThanOrEqualTo(1);

        RuleFor(x => x.PageSize)
            .InclusiveBetween(1, 100);

        RuleFor(x => x.Status)
            .IsInEnum()
            .When(x => x.Status.HasValue);

        RuleFor(x => x.Role)
            .Must(role => SupportedRoles.Contains(role!.Trim()))
            .When(x => !string.IsNullOrWhiteSpace(x.Role))
            .WithMessage("Role filter must be one of: User, Editor, Admin.");

        RuleFor(x => x.Q)
            .MaximumLength(100)
            .When(x => x.Q is not null);
    }
}

public sealed class UpdateUserRolesRequestValidator : AbstractValidator<UpdateUserRolesRequest>
{
    public UpdateUserRolesRequestValidator()
    {
        RuleFor(x => x.RoleIds)
            .Cascade(CascadeMode.Stop)
            .NotNull()
            .NotEmpty()
            .WithMessage("At least one roleId must be specified.");

        RuleForEach(x => x.RoleIds)
            .GreaterThan(0)
            .WithMessage("RoleId must be a positive integer.");
    }
}

public sealed class UpdateUserStatusRequestValidator : AbstractValidator<UpdateUserStatusRequest>
{
    public UpdateUserStatusRequestValidator()
    {
        RuleFor(x => x.Status)
            .Cascade(CascadeMode.Stop)
            .NotNull()
            .IsInEnum()
            .Must(s => s is UserStatus.Active or UserStatus.Locked)
            .WithMessage("Status must be either Active or Locked.");
    }
}
