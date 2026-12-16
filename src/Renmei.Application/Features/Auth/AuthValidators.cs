using FluentValidation;
using Renmei.Domain.Learning;

namespace Renmei.Application.Features.Auth;

internal static class AuthValidationRules
{
    public static bool IsAcceptableEmail(string? rawEmail)
    {
        if (string.IsNullOrWhiteSpace(rawEmail))
        {
            return false;
        }

        var email = rawEmail.Trim();
        if (email.Length is < 3 or > 256 || email.Any(char.IsWhiteSpace))
        {
            return false;
        }

        var atIndex = email.IndexOf('@');
        if (atIndex <= 0 || atIndex != email.LastIndexOf('@') || atIndex == email.Length - 1)
        {
            return false;
        }

        var domain = email[(atIndex + 1)..];
        return domain.Contains('.', StringComparison.Ordinal)
               && !domain.StartsWith('.')
               && !domain.EndsWith('.');
    }
}

public sealed class RegisterRequestValidator : AbstractValidator<RegisterRequest>
{
    public RegisterRequestValidator()
    {
        RuleFor(x => x.Email)
            .Cascade(CascadeMode.Stop)
            .NotEmpty()
            .MaximumLength(256)
            .Must(AuthValidationRules.IsAcceptableEmail)
            .WithMessage("Email must be a valid email address.");

        RuleFor(x => x.Password)
            .Cascade(CascadeMode.Stop)
            .NotEmpty()
            .MinimumLength(8)
            .MaximumLength(128);

        RuleFor(x => x.DisplayName)
            .Must(d => d!.Trim().Length <= 100)
            .When(x => !string.IsNullOrWhiteSpace(x.DisplayName))
            .WithMessage("DisplayName cannot exceed 100 characters.");

        RuleFor(x => x.TimeZone)
            .Cascade(CascadeMode.Stop)
            .Must(tz => tz!.Trim().Length <= StudyDateResolver.MaxTimeZoneIdLength)
            .WithMessage($"TimeZone cannot exceed {StudyDateResolver.MaxTimeZoneIdLength} characters.")
            .Must(StudyDateResolver.IsValidTimeZoneId)
            .WithMessage("TimeZone must be a valid IANA or system time zone identifier.")
            .When(x => !string.IsNullOrWhiteSpace(x.TimeZone));
    }
}

public sealed class RegisterCommandValidator : AbstractValidator<RegisterCommand>
{
    public RegisterCommandValidator()
    {
        RuleFor(x => x.Email)
            .Cascade(CascadeMode.Stop)
            .NotEmpty()
            .Must(e => e.Trim().Length <= 256)
            .WithMessage("Email cannot exceed 256 characters.")
            .Must(AuthValidationRules.IsAcceptableEmail)
            .WithMessage("Email must be a valid email address.");

        RuleFor(x => x.Password)
            .Cascade(CascadeMode.Stop)
            .NotEmpty()
            .MinimumLength(8)
            .MaximumLength(128);

        RuleFor(x => x.DisplayName)
            .Must(d => d!.Trim().Length <= 100)
            .When(x => !string.IsNullOrWhiteSpace(x.DisplayName))
            .WithMessage("DisplayName cannot exceed 100 characters.");

        RuleFor(x => x.TimeZone)
            .Cascade(CascadeMode.Stop)
            .Must(tz => tz!.Trim().Length <= StudyDateResolver.MaxTimeZoneIdLength)
            .WithMessage($"TimeZone cannot exceed {StudyDateResolver.MaxTimeZoneIdLength} characters.")
            .Must(StudyDateResolver.IsValidTimeZoneId)
            .WithMessage("TimeZone must be a valid IANA or system time zone identifier.")
            .When(x => !string.IsNullOrWhiteSpace(x.TimeZone));
    }
}

public sealed class LoginRequestValidator : AbstractValidator<LoginRequest>
{
    public LoginRequestValidator()
    {
        RuleFor(x => x.Email)
            .Cascade(CascadeMode.Stop)
            .NotEmpty()
            .MaximumLength(256);

        RuleFor(x => x.Password)
            .Cascade(CascadeMode.Stop)
            .NotEmpty()
            .MaximumLength(128);
    }
}

public sealed class RefreshRequestValidator : AbstractValidator<RefreshRequest>
{
    public RefreshRequestValidator()
    {
        RuleFor(x => x.RefreshToken)
            .Cascade(CascadeMode.Stop)
            .NotEmpty()
            .MaximumLength(256);
    }
}
