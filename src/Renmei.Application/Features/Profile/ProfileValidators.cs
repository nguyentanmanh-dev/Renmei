using System.Globalization;
using FluentValidation;
using Renmei.Domain.Learning;
using Renmei.Domain.Users;

namespace Renmei.Application.Features.Profile;

public sealed class UpdateProfileRequestValidator : AbstractValidator<UpdateProfileRequest>
{
    public UpdateProfileRequestValidator()
    {
        RuleFor(x => x.DisplayName)
            .Must(d => d!.Trim().Length <= User.MaxDisplayNameLength)
            .When(x => !string.IsNullOrWhiteSpace(x.DisplayName))
            .WithMessage($"DisplayName cannot exceed {User.MaxDisplayNameLength} characters.");

        RuleFor(x => x.DailyNewCardGoal)
            .InclusiveBetween(User.MinDailyNewCardGoal, User.MaxDailyNewCardGoal)
            .When(x => x.DailyNewCardGoal.HasValue)
            .WithMessage($"DailyNewCardGoal must be between {User.MinDailyNewCardGoal} and {User.MaxDailyNewCardGoal}.");

        RuleFor(x => x.TimeZone)
            .Cascade(CascadeMode.Stop)
            .Must(tz => !string.IsNullOrWhiteSpace(tz))
            .WithMessage("TimeZone cannot be empty when specified.")
            .Must(tz => tz!.Trim().Length <= StudyDateResolver.MaxTimeZoneIdLength)
            .WithMessage($"TimeZone cannot exceed {StudyDateResolver.MaxTimeZoneIdLength} characters.")
            .Must(StudyDateResolver.IsValidTimeZoneId)
            .WithMessage("TimeZone must be a valid IANA or system time zone identifier.")
            .When(x => x.TimeZone is not null);

        RuleFor(x => x.PreferredStudyTime)
            .Must(raw => TimeOnly.TryParseExact(
                raw!.Trim(),
                "HH:mm",
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out _))
            .When(x => !string.IsNullOrWhiteSpace(x.PreferredStudyTime))
            .WithMessage("PreferredStudyTime must use 24-hour 'HH:mm' format (e.g. '20:00').");

        RuleFor(x => x.CurrentLevel)
            .InclusiveBetween(User.MinJlptLevel, User.MaxJlptLevel)
            .When(x => x.CurrentLevel.HasValue)
            .WithMessage($"CurrentLevel must be between {User.MinJlptLevel} (N1) and {User.MaxJlptLevel} (N5).");
    }
}
