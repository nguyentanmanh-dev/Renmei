using System.Text;
using Importer.Models;
using Importer.Reporting;
using Importer.Sources;
using Importer.Validation;

var dataDir = ResolveArg(args, "--data-dir") ?? Path.Combine(Directory.GetCurrentDirectory(), "data");
var mediaDir = ResolveArg(args, "--media-dir") ?? Path.Combine(Directory.GetCurrentDirectory(), "media");
var sourcesPath = ResolveArg(args, "--sources") ?? Path.Combine(dataDir, "Content_Sources.json");
var approvedPath = ResolveArg(args, "--approved-n5") ?? Path.Combine(dataDir, "curated", "N5_Approved.txt");
var inputCsvPath = ResolveArg(args, "--input") ?? Path.Combine(dataDir, "curated", "Kanji_Curated.csv");
var reportPath = ResolveArg(args, "--output");

if (!File.Exists(sourcesPath) || !File.Exists(approvedPath) || !File.Exists(inputCsvPath))
{
    Console.Error.WriteLine("Không tìm thấy đầy đủ tệp dữ liệu đầu vào (Content_Sources.json, N5_Approved.txt, Kanji_Curated.csv).");
    return 1;
}

var sources = await ContentSourceLoader.LoadFromFileAsync(sourcesPath);
var approvedN5 = (await File.ReadAllLinesAsync(approvedPath))
    .Select(line => line.Trim())
    .Where(line => !string.IsNullOrEmpty(line));

var records = await ReadCuratedCsvAsync(inputCsvPath, mediaDir);
var validator = new KanjiImportValidator(sources, approvedN5, existingDbKanji: []);
var processedInFile = new HashSet<string>(StringComparer.Ordinal);
var summary = new ImportReportSummary { ExecutedAt = DateTime.UtcNow };

foreach (var record in records)
{
    var res = validator.ProcessRecord(record, processedInFile);
    summary.TotalRows++;
    summary.Details.Add(res);
    summary.StatusCounts[res.Status] = summary.StatusCounts.GetValueOrDefault(res.Status) + 1;

    switch (res.Status)
    {
        case "Rejected":
            summary.RejectedRows++;
            break;
        case "Skipped":
            summary.SkippedDuplicates++;
            break;
        default:
            summary.InsertedRows++;
            break;
    }
}

if (!string.IsNullOrWhiteSpace(reportPath))
{
    await ReportWriter.SaveReportAsync(summary, reportPath);
}
else
{
    ReportWriter.PrintSummary(summary);
}

return summary.RejectedRows > 0 ? 2 : 0;

static string? ResolveArg(string[] cliArgs, string key)
{
    for (var i = 0; i < cliArgs.Length - 1; i++)
    {
        if (string.Equals(cliArgs[i], key, StringComparison.OrdinalIgnoreCase))
        {
            return cliArgs[i + 1];
        }
    }

    return null;
}

static async Task<List<RawKanjiRecord>> ReadCuratedCsvAsync(string csvPath, string mediaRootDir)
{
    var lines = await File.ReadAllLinesAsync(csvPath, Encoding.UTF8);
    var list = new List<RawKanjiRecord>();

    for (var i = 1; i < lines.Length; i++)
    {
        var line = lines[i];
        if (string.IsNullOrWhiteSpace(line))
        {
            continue;
        }

        var cols = SplitSemicolonCsvLine(line);
        if (cols.Count < 10)
        {
            continue;
        }

        var character = cols[0].Trim();
        int? jlptLevel = int.TryParse(cols[1].Trim(), out var lvl) ? lvl : null;

        var csvImage = cols.Count > 11 ? cols[11].Trim() : string.Empty;
        var csvStroke = cols.Count > 12 ? cols[12].Trim() : string.Empty;
        var csvAudio = cols.Count > 13 ? cols[13].Trim() : string.Empty;

        var (diskImage, diskStroke, diskAudio) = ResolveDiscoveredMediaUrls(mediaRootDir, character, jlptLevel);

        list.Add(new RawKanjiRecord
        {
            Character = character,
            JlptLevel = jlptLevel,
            HanViet = cols[2].Trim(),
            Onyomi = SplitMultiValues(cols[3]),
            Kunyomi = SplitMultiValues(cols[4]),
            MeaningsVi = SplitMultiValues(cols[5]),
            Examples = SplitMultiValues(cols[6]),
            MnemonicImageUrl = !string.IsNullOrWhiteSpace(csvImage) ? csvImage : diskImage,
            StrokeOrderAnimationUrl = !string.IsNullOrWhiteSpace(csvStroke) ? csvStroke : diskStroke,
            AudioUrl = !string.IsNullOrWhiteSpace(csvAudio) ? csvAudio : diskAudio,
            SourceId = cols[8].Trim(),
            SourceRef = cols[9].Trim()
        });
    }

    return list;
}

static (string ImageUrl, string StrokeAnimationUrl, string AudioUrl) ResolveDiscoveredMediaUrls(
    string mediaRootDir,
    string character,
    int? jlptLevel)
{
    if (string.IsNullOrWhiteSpace(mediaRootDir)
        || string.IsNullOrWhiteSpace(character)
        || jlptLevel is null or < 1 or > 5
        || !Directory.Exists(mediaRootDir))
    {
        return (string.Empty, string.Empty, string.Empty);
    }

    var runes = character.EnumerateRunes().ToList();
    if (runes.Count != 1)
    {
        return (string.Empty, string.Empty, string.Empty);
    }

    var hex = runes[0].Value.ToString("x4");
    var levelFolder = $"n{jlptLevel.Value}";

    var imageUrl = FindFirstExistingAssetUrl(
        mediaRootDir,
        levelFolder,
        "image",
        [$"{hex}.webp", $"{hex}.png"]);

    var strokeUrl = FindFirstExistingAssetUrl(
        mediaRootDir,
        levelFolder,
        "stroke",
        [$"{hex}.mp4", $"{hex}.gif", $"{hex}.webm"]);

    var audioUrl = FindFirstExistingAssetUrl(
        mediaRootDir,
        levelFolder,
        "audio",
        [$"{hex}-1.opus", $"{hex}-1.mp3", $"{hex}.opus", $"{hex}.mp3"]);

    return (imageUrl, strokeUrl, audioUrl);
}

static string FindFirstExistingAssetUrl(
    string mediaRootDir,
    string levelFolder,
    string categoryFolder,
    IReadOnlyList<string> candidateFileNames)
{
    foreach (var fileName in candidateFileNames)
    {
        var physicalPath = Path.Combine(mediaRootDir, levelFolder, categoryFolder, fileName);
        if (File.Exists(physicalPath))
        {
            return $"/media/{levelFolder}/{categoryFolder}/{fileName}";
        }
    }

    return string.Empty;
}

static List<string> SplitMultiValues(string raw)
    => string.IsNullOrWhiteSpace(raw)
        ? []
        : raw.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();

static List<string> SplitSemicolonCsvLine(string line)
{
    var result = new List<string>();
    var sb = new StringBuilder();
    var inQuotes = false;

    for (var i = 0; i < line.Length; i++)
    {
        var ch = line[i];
        if (ch == '"')
        {
            if (inQuotes && i + 1 < line.Length && line[i + 1] == '"')
            {
                sb.Append('"');
                i++;
            }
            else
            {
                inQuotes = !inQuotes;
            }
        }
        else if (ch == ';' && !inQuotes)
        {
            result.Add(sb.ToString());
            sb.Clear();
        }
        else
        {
            sb.Append(ch);
        }
    }

    result.Add(sb.ToString());
    return result;
}
