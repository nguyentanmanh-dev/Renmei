using System.Text;
using Importer.Models;

namespace Importer.Validation;

public class KanjiImportValidator
{
    private readonly Dictionary<string, ContentSource> _sources;
    private readonly HashSet<string> _approvedN5Set;
    private readonly HashSet<string> _existingDbKanji;

    public KanjiImportValidator(
        IEnumerable<ContentSource> sources,
        IEnumerable<string> approvedN5List,
        IEnumerable<string> existingDbKanji)
    {
        _sources = sources.ToDictionary(s => s.Id, s => s, StringComparer.OrdinalIgnoreCase);
        _approvedN5Set = new HashSet<string>(approvedN5List, StringComparer.Ordinal);
        _existingDbKanji = new HashSet<string>(existingDbKanji, StringComparer.Ordinal);
    }

    public ProcessedKanjiResult ProcessRecord(RawKanjiRecord record, HashSet<string> processedInFile)
    {
        ArgumentNullException.ThrowIfNull(record);
        ArgumentNullException.ThrowIfNull(processedInFile);

        var result = new ProcessedKanjiResult
        {
            Character = record.Character,
            Level = record.JlptLevel ?? 0
        };

        if (!_sources.TryGetValue(record.SourceId ?? string.Empty, out var source))
        {
            result.Issues.Add("LICENSE_MISSING");
        }
        else if (string.IsNullOrWhiteSpace(source.LicenseCheckedAt))
        {
            result.Issues.Add("LICENSE_UNVERIFIED");
        }

        if (string.IsNullOrWhiteSpace(record.SourceRef) || record.JlptLevel is null or < 1 or > 5)
        {
            result.Issues.Add("PROVENANCE_MISSING");
        }

        if (!string.IsNullOrWhiteSpace(record.Character))
        {
            if (!processedInFile.Add(record.Character))
            {
                result.Issues.Add("DUPLICATE_IN_FILE");
            }

            if (_existingDbKanji.Contains(record.Character))
            {
                result.Issues.Add("DUPLICATE_IN_DB");
            }
        }

        if (string.IsNullOrWhiteSpace(record.Character))
        {
            result.Issues.Add("REQUIRED_MISSING:character");
        }

        if (record.Onyomi.Count == 0 && record.Kunyomi.Count == 0)
        {
            result.Issues.Add("REQUIRED_MISSING:readings");
        }
        else if (record.Onyomi.Concat(record.Kunyomi).Any(r => !IsValidKanaReading(r)))
        {
            result.Issues.Add("INVALID_FORMAT:readings");
        }

        if (record.MeaningsVi.Count == 0)
        {
            result.Issues.Add("REQUIRED_MISSING:meanings_vi");
        }

        if (record.Examples.Count == 0)
        {
            result.Issues.Add("REQUIRED_MISSING:examples");
        }

        if (string.IsNullOrWhiteSpace(record.HanViet))
        {
            result.Issues.Add("REQUIRED_MISSING:han_viet");
        }

        if (string.IsNullOrWhiteSpace(record.MnemonicImageUrl))
        {
            result.Issues.Add("MEDIA_MISSING:mnemonic_image");
        }

        if (string.IsNullOrWhiteSpace(record.StrokeOrderAnimationUrl))
        {
            result.Issues.Add("MEDIA_MISSING:stroke_order_animation");
        }

        if (string.IsNullOrWhiteSpace(record.AudioUrl))
        {
            result.Issues.Add("MEDIA_MISSING:audio");
        }

        var hasCriticalError = result.Issues.Any(i =>
            i is "LICENSE_MISSING" or "LICENSE_UNVERIFIED" or "PROVENANCE_MISSING" or "DUPLICATE_IN_FILE");

        var hasMissingOrInvalidText = result.Issues.Any(i =>
            i.StartsWith("REQUIRED_MISSING", StringComparison.Ordinal)
            || i.StartsWith("INVALID_FORMAT", StringComparison.Ordinal));

        var hasMissingMedia = result.Issues.Any(i =>
            i.StartsWith("MEDIA_MISSING", StringComparison.Ordinal));

        if (hasCriticalError)
        {
            result.Status = "Rejected";
        }
        else if (result.Issues.Contains("DUPLICATE_IN_DB"))
        {
            result.Status = "Skipped";
        }
        else if (hasMissingOrInvalidText || record.JlptLevel is <= 3)
        {
            result.Status = "Draft";
        }
        else if (hasMissingMedia)
        {
            // FR-005 AC-01: Chữ thiếu media (hình minh họa, ảnh động/GIF nét viết, âm thanh) giữ ở InReview (hoặc Draft với N3..N1)
            result.Status = "InReview";
        }
        else if (record.JlptLevel == 5)
        {
            result.Status = _approvedN5Set.Contains(record.Character) ? "Published" : "InReview";
        }
        else
        {
            result.Status = "InReview";
        }

        return result;
    }

    public static bool IsValidKanaReading(string? reading)
    {
        if (string.IsNullOrWhiteSpace(reading))
        {
            return false;
        }

        var normalized = reading.Trim().Normalize(NormalizationForm.FormC);
        var hasKanaLetter = false;

        foreach (var rune in normalized.EnumerateRunes())
        {
            var code = rune.Value;
            if (IsHiraganaLetter(code) || IsKatakanaLetter(code))
            {
                hasKanaLetter = true;
                continue;
            }

            if (IsAllowedReadingSeparator(code))
            {
                continue;
            }

            return false;
        }

        return hasKanaLetter;
    }

    private static bool IsHiraganaLetter(int code)
        => code is >= 0x3041 and <= 0x3096
           || code is 0x309D or 0x309E or 0x309F;

    private static bool IsKatakanaLetter(int code)
        => code is >= 0x30A1 and <= 0x30FA
           || code is >= 0x30FD and <= 0x30FF
           || code is >= 0x31F0 and <= 0x31FF;

    private static bool IsAllowedReadingSeparator(int code)
        => code is '.' or '-' or 0xFF0D or 0xFF0E or 0x30FB or 0x30FC or 0x301C or 0xFF5E or 0x3099 or 0x309A;
}
