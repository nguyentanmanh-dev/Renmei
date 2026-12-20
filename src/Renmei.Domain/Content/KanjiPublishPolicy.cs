using System.Text;

namespace Renmei.Domain.Content;

/// <summary>
/// Quy tắc kiểm duyệt xuất bản thẻ Kanji ra ứng dụng người học (FR-005 AC-01, AC-02 &amp; FR-010 AC-02):
/// Chữ Kanji chỉ được phép ở trạng thái Published khi có đầy đủ:
/// 1. Hình ảnh minh họa gợi nhớ (MnemonicImageUrl)
/// 2. Ảnh động / GIF nét viết (StrokeOrderAnimationUrl)
/// 3. Âm thanh phát âm (AudioUrl)
/// 4. Phiên âm Hiragana/Katakana chuẩn (Readings &gt;= 1 và mọi bản ghi phiên âm đều hợp lệ)
/// 5. Nghĩa / âm Hán Việt (Meanings &gt;= 1)
/// Chữ thiếu media được phép lưu và luân chuyển ở trạng thái Draft hoặc InReview.
/// </summary>
public static class KanjiPublishPolicy
{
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

    public static IReadOnlyList<string> GetMissingReviewRequirements(
        IReadOnlyCollection<KanjiReading> readings,
        IReadOnlyCollection<KanjiMeaning> meanings)
    {
        ArgumentNullException.ThrowIfNull(readings);
        ArgumentNullException.ThrowIfNull(meanings);

        var missing = new List<string>(2);

        if (readings.Count == 0 || readings.Any(r => !IsValidKanaReading(r.Reading)))
        {
            missing.Add("readings (Hiragana/Katakana)");
        }

        if (meanings.Count == 0 || meanings.Any(m => string.IsNullOrWhiteSpace(m.Text)))
        {
            missing.Add("meanings");
        }

        return missing;
    }

    public static IReadOnlyList<string> GetMissingPublishRequirements(
        string? mnemonicImageUrl,
        string? strokeOrderAnimationUrl,
        string? audioUrl,
        IReadOnlyCollection<KanjiReading> readings,
        IReadOnlyCollection<KanjiMeaning> meanings)
    {
        ArgumentNullException.ThrowIfNull(readings);
        ArgumentNullException.ThrowIfNull(meanings);

        var missing = new List<string>(5);

        if (string.IsNullOrWhiteSpace(mnemonicImageUrl))
        {
            missing.Add("mnemonicImageUrl");
        }

        if (string.IsNullOrWhiteSpace(strokeOrderAnimationUrl))
        {
            missing.Add("strokeOrderAnimationUrl");
        }

        if (string.IsNullOrWhiteSpace(audioUrl))
        {
            missing.Add("audioUrl");
        }

        if (readings.Count == 0 || readings.Any(r => !IsValidKanaReading(r.Reading)))
        {
            missing.Add("readings (Hiragana/Katakana)");
        }

        if (meanings.Count == 0 || meanings.Any(m => string.IsNullOrWhiteSpace(m.Text)))
        {
            missing.Add("meanings");
        }

        return missing;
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
