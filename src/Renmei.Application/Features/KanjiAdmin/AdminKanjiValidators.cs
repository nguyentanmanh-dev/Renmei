using System.Text;
using FluentValidation;
using Renmei.Domain.Content;

namespace Renmei.Application.Features.KanjiAdmin;

public sealed class ListAdminKanjiRequestValidator : AbstractValidator<ListAdminKanjiRequest>
{
    public ListAdminKanjiRequestValidator()
    {
        RuleFor(x => x.Page)
            .GreaterThanOrEqualTo(1);

        RuleFor(x => x.PageSize)
            .InclusiveBetween(1, 100);

        RuleFor(x => x.Level)
            .InclusiveBetween(1, 5)
            .When(x => x.Level.HasValue);

        RuleFor(x => x.Status)
            .IsInEnum()
            .When(x => x.Status.HasValue);

        RuleFor(x => x.Q)
            .MaximumLength(50)
            .When(x => x.Q is not null);
    }
}

public sealed class ReturnDraftKanjiRequestValidator : AbstractValidator<ReturnDraftKanjiRequest>
{
    public ReturnDraftKanjiRequestValidator()
    {
        RuleFor(x => x.Reason)
            .Must(r => r!.Trim().Length <= 500)
            .When(x => !string.IsNullOrWhiteSpace(x.Reason))
            .WithMessage("Reason cannot exceed 500 characters.");
    }
}

public sealed class RollbackKanjiRevisionRequestValidator : AbstractValidator<RollbackKanjiRevisionRequest>
{
    public RollbackKanjiRevisionRequestValidator()
    {
        RuleFor(x => x.Reason)
            .Must(r => r!.Trim().Length <= 500)
            .When(x => !string.IsNullOrWhiteSpace(x.Reason))
            .WithMessage("Reason cannot exceed 500 characters.");
    }
}

public sealed class SaveReadingRequestValidator : AbstractValidator<SaveReadingRequest>
{
    public SaveReadingRequestValidator()
    {
        RuleFor(x => x.Type)
            .IsInEnum();

        RuleFor(x => x.Kana)
            .Cascade(CascadeMode.Stop)
            .NotEmpty()
            .Must(k => k.Trim().Length <= 50)
            .WithMessage("Kana cannot exceed 50 characters.")
            .Must(KanjiPublishPolicy.IsValidKanaReading)
            .WithMessage("Kana must contain valid Japanese Hiragana or Katakana characters.");

        RuleFor(x => x.Romaji)
            .Must(r => r!.Trim().Length <= 50)
            .When(x => x.Romaji is not null)
            .WithMessage("Romaji cannot exceed 50 characters.");
    }
}

public sealed class SaveMeaningRequestValidator : AbstractValidator<SaveMeaningRequest>
{
    public SaveMeaningRequestValidator()
    {
        RuleFor(x => x.Language)
            .Cascade(CascadeMode.Stop)
            .NotEmpty()
            .Must(IsSupportedLanguage)
            .WithMessage("Language must be 'vi' or 'en'.");

        RuleFor(x => x.Type)
            .IsInEnum();

        RuleFor(x => x.Text)
            .Cascade(CascadeMode.Stop)
            .NotEmpty()
            .Must(t => t.Trim().Length <= 300)
            .WithMessage("Meaning text cannot exceed 300 characters.");
    }

    private static bool IsSupportedLanguage(string? language)
        => language?.Trim().ToLowerInvariant() is "vi" or "en";
}

public sealed class SaveExampleWordRequestValidator : AbstractValidator<SaveExampleWordRequest>
{
    public SaveExampleWordRequestValidator()
    {
        RuleFor(x => x.Word)
            .Cascade(CascadeMode.Stop)
            .NotEmpty()
            .Must(w => w.Trim().Length <= 100)
            .WithMessage("Word cannot exceed 100 characters.");

        RuleFor(x => x.Reading)
            .Cascade(CascadeMode.Stop)
            .NotEmpty()
            .Must(r => r.Trim().Length <= 100)
            .WithMessage("Reading cannot exceed 100 characters.");

        RuleFor(x => x.MeaningVi)
            .Cascade(CascadeMode.Stop)
            .NotEmpty()
            .Must(m => m.Trim().Length <= 300)
            .WithMessage("MeaningVi cannot exceed 300 characters.");

        RuleFor(x => x.SentenceJa)
            .Must(s => s!.Trim().Length <= 500)
            .When(x => x.SentenceJa is not null)
            .WithMessage("SentenceJa cannot exceed 500 characters.");
    }
}

public sealed class SaveKanjiRequestValidator : AbstractValidator<SaveKanjiRequest>
{
    public const int MaxCollectionItems = 50;

    public SaveKanjiRequestValidator()
    {
        RuleFor(x => x.Character)
            .Cascade(CascadeMode.Stop)
            .NotEmpty()
            .Must(IsSingleNonWhitespaceRune)
            .WithMessage("Character must be a single non-whitespace Unicode rune.");

        RuleFor(x => x.JlptLevel)
            .InclusiveBetween(1, 5);

        RuleFor(x => x.StrokeCount)
            .GreaterThan(0)
            .When(x => x.StrokeCount.HasValue);

        RuleFor(x => x.Radical)
            .MaximumLength(4)
            .When(x => x.Radical is not null);

        RuleFor(x => x.MnemonicVi)
            .MaximumLength(500)
            .When(x => x.MnemonicVi is not null);

        RuleFor(x => x.MnemonicImageUrl)
            .Must(IsSafeMediaUrl)
            .WithMessage("MnemonicImageUrl must be a relative path or https URL up to 500 characters.");

        RuleFor(x => x.StrokeOrderAnimationUrl)
            .Must(IsSafeMediaUrl)
            .WithMessage("StrokeOrderAnimationUrl must be a relative path or https URL up to 500 characters.");

        RuleFor(x => x.AudioUrl)
            .Must(IsSafeMediaUrl)
            .WithMessage("AudioUrl must be a relative path or https URL up to 500 characters.");

        RuleFor(x => x.Readings)
            .Must(c => c!.Count <= MaxCollectionItems)
            .When(x => x.Readings is not null)
            .WithMessage($"Readings cannot exceed {MaxCollectionItems} items.");

        RuleForEach(x => x.Readings)
            .NotNull()
            .SetValidator(new SaveReadingRequestValidator());

        RuleFor(x => x.Meanings)
            .Must(c => c!.Count <= MaxCollectionItems)
            .When(x => x.Meanings is not null)
            .WithMessage($"Meanings cannot exceed {MaxCollectionItems} items.");

        RuleForEach(x => x.Meanings)
            .NotNull()
            .SetValidator(new SaveMeaningRequestValidator());

        RuleFor(x => x.ExampleWords)
            .Must(c => c!.Count <= MaxCollectionItems)
            .When(x => x.ExampleWords is not null)
            .WithMessage($"ExampleWords cannot exceed {MaxCollectionItems} items.");

        RuleForEach(x => x.ExampleWords)
            .NotNull()
            .SetValidator(new SaveExampleWordRequestValidator());
    }

    internal static bool IsSingleNonWhitespaceRune(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        var normalized = raw.Trim().Normalize(NormalizationForm.FormC);
        return normalized.Length > 0
               && !normalized.Any(char.IsWhiteSpace)
               && normalized.EnumerateRunes().Count() == 1;
    }

    internal static bool IsSafeMediaUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return true;
        }

        var trimmed = url.Trim();
        if (trimmed.Length > 500)
        {
            return false;
        }

        if (trimmed.StartsWith('/') && !trimmed.StartsWith("//", StringComparison.Ordinal))
        {
            return true;
        }

        return Uri.TryCreate(trimmed, UriKind.Absolute, out var uri)
               && string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase);
    }
}
