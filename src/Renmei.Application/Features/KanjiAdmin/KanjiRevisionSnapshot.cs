using System.Text.Json;
using System.Text.Json.Serialization;
using Renmei.Application.Features.Auditing;
using Renmei.Domain.Enums;

namespace Renmei.Application.Features.KanjiAdmin;

public sealed record KanjiRevisionReadingSnapshot(
    ReadingType Type,
    string Kana,
    string? Romaji = null,
    bool? IsPrimary = null,
    int? SortOrder = null);

public sealed record KanjiRevisionMeaningSnapshot(
    string Language,
    MeaningType Type,
    string Text,
    int SortOrder = 0,
    bool? IsPrimary = null);

public sealed record KanjiRevisionExampleWordSnapshot(
    string Word,
    string Reading,
    string MeaningVi,
    string? SentenceJa = null,
    int? JlptLevel = null,
    string? SourceRef = null,
    int? SortOrder = null,
    int? SourceId = null);

public sealed record KanjiRevisionSnapshot(
    int Id,
    string Character,
    int JlptLevel,
    int Version,
    int? StrokeCount,
    string? Radical,
    string? MnemonicVi,
    string? MnemonicImageUrl,
    string? StrokeOrderAnimationUrl,
    string? AudioUrl,
    int SourceId,
    IReadOnlyList<KanjiRevisionReadingSnapshot>? Readings,
    IReadOnlyList<KanjiRevisionMeaningSnapshot>? Meanings,
    IReadOnlyList<KanjiRevisionExampleWordSnapshot>? ExampleWords,
    string? Status = null,
    DateTime? PublishedAt = null)
{
    private static readonly JsonSerializerOptions DeserializerOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public static KanjiRevisionSnapshot FromEntity(Domain.Content.Kanji k)
    {
        ArgumentNullException.ThrowIfNull(k);

        return new KanjiRevisionSnapshot(
            Id: k.Id,
            Character: k.Character,
            JlptLevel: k.JlptLevel,
            Version: k.Version,
            StrokeCount: k.StrokeCount,
            Radical: k.Radical,
            MnemonicVi: k.MnemonicVi,
            MnemonicImageUrl: k.MnemonicImageUrl,
            StrokeOrderAnimationUrl: k.StrokeOrderAnimationUrl,
            AudioUrl: k.AudioUrl,
            SourceId: k.SourceId,
            Readings: k.Readings
                .OrderBy(r => r.SortOrder)
                .ThenBy(r => r.Id)
                .Select(r => new KanjiRevisionReadingSnapshot(
                    r.Type,
                    r.Reading,
                    r.Romaji,
                    r.IsPrimary,
                    r.SortOrder))
                .ToList(),
            Meanings: k.Meanings
                .OrderBy(m => m.SortOrder)
                .ThenBy(m => m.Id)
                .Select(m => new KanjiRevisionMeaningSnapshot(
                    m.Language,
                    m.Type,
                    m.Text,
                    m.SortOrder,
                    m.IsPrimary))
                .ToList(),
            ExampleWords: k.ExampleWords
                .OrderBy(e => e.SortOrder)
                .ThenBy(e => e.Id)
                .Select(e => new KanjiRevisionExampleWordSnapshot(
                    e.Word,
                    e.Reading,
                    e.MeaningVi,
                    e.SentenceJa,
                    e.JlptLevel,
                    e.SourceRef,
                    e.SortOrder,
                    e.SourceId))
                .ToList(),
            Status: k.Status.ToString(),
            PublishedAt: k.PublishedAt);
    }

    public static string SerializeEntity(Domain.Content.Kanji k)
        => JsonSerializer.Serialize(FromEntity(k), AuditLogRecorder.SerializerOptions);

    public static bool TryDeserialize(string? contentJson, out KanjiRevisionSnapshot? snapshot)
    {
        snapshot = null;
        if (string.IsNullOrWhiteSpace(contentJson))
        {
            return false;
        }

        try
        {
            var parsed = JsonSerializer.Deserialize<KanjiRevisionSnapshot>(contentJson, DeserializerOptions);
            if (parsed is null
                || string.IsNullOrWhiteSpace(parsed.Character)
                || parsed.JlptLevel is < 1 or > 5)
            {
                return false;
            }

            snapshot = parsed;
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }
}
