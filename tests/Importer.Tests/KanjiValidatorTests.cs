using Importer.Models;
using Importer.Sources;
using Importer.Validation;

namespace Importer.Tests;

public class ContentSourceLoaderTests
{
    private const string ValidJson = """
    [
      { "id": "KANJIDIC2", "name": "KANJIDIC2", "usage": "core", "license": "CC BY-SA 4.0",
        "licenseUrl": "u", "attributionText": "a", "url": "u", "licenseCheckedAt": "14-11-2026" },
      { "id": "TANOS_JLPT", "name": "tanos", "usage": "jlpt-level", "license": "chưa xác định",
        "licenseUrl": "", "attributionText": "a", "url": "", "licenseCheckedAt": "" }
    ]
    """;

    private static RawKanjiRecord ValidN5Record(string character = "学", string sourceId = "KANJIDIC2") => new()
    {
        Character = character,
        JlptLevel = 5,
        HanViet = "học",
        MeaningsVi = ["học"],
        Onyomi = ["ガク"],
        Examples = ["学生 (がくせい) - học sinh"],
        SourceId = sourceId,
        SourceRef = $"KANJIDIC2-{character}"
    };

    [Fact]
    public void Parse_Maps_CamelCase_Fields_Correctly()
    {
        var sources = ContentSourceLoader.Parse(ValidJson);

        Assert.Equal(2, sources.Count);
        Assert.Equal("KANJIDIC2", sources[0].Id);
        Assert.Equal("u", sources[0].Url);
        Assert.Equal("14-11-2026", sources[0].LicenseCheckedAt);
        Assert.Equal("", sources[1].Url);
        Assert.Equal("", sources[1].LicenseCheckedAt);
    }

    [Fact]
    public void Parse_Throws_When_Id_Is_Missing()
    {
        const string json = """[ { "name": "KANJIDIC2", "licenseCheckedAt": "14-11-2026" } ]""";

        var ex = Assert.Throws<InvalidDataException>(() => ContentSourceLoader.Parse(json));
        Assert.Contains("thiếu trường 'id'", ex.Message);
    }

    [Fact]
    public void Parse_Throws_When_Id_Is_Duplicated()
    {
        const string json = """
        [ { "id": "KANJIDIC2", "name": "A", "licenseCheckedAt": "10-11-2026" },
          { "id": "kanjidic2", "name": "B", "licenseCheckedAt": "14-11-2026" } ]
        """;

        var ex = Assert.Throws<InvalidDataException>(() => ContentSourceLoader.Parse(json));
        Assert.Contains("bị trùng", ex.Message);
    }

    [Fact]
    public void Unverified_Source_Loads_But_Records_From_It_Are_Rejected()
    {
        var sources = ContentSourceLoader.Parse(ValidJson);
        var validator = new KanjiImportValidator(sources, ["学"], []);

        var record = ValidN5Record(sourceId: "TANOS_JLPT");
        var result = validator.ProcessRecord(record, []);

        Assert.Contains("LICENSE_UNVERIFIED", result.Issues);
        Assert.Equal("Rejected", result.Status);
    }

    [Fact]
    public void Unknown_Source_Is_Rejected_With_LicenseMissing()
    {
        var sources = ContentSourceLoader.Parse(ValidJson);
        var validator = new KanjiImportValidator(sources, ["学"], []);

        var record = ValidN5Record(sourceId: "UNKNOWN_SRC");
        var result = validator.ProcessRecord(record, []);

        Assert.Contains("LICENSE_MISSING", result.Issues);
        Assert.Equal("Rejected", result.Status);
    }

    [Fact]
    public void Duplicate_In_Db_Returns_Skipped_And_Duplicate_In_File_Returns_Rejected()
    {
        var sources = ContentSourceLoader.Parse(ValidJson);
        var validator = new KanjiImportValidator(sources, ["学", "日"], existingDbKanji: ["日"]);
        var processedInFile = new HashSet<string>(StringComparer.Ordinal);

        var dbDup = validator.ProcessRecord(ValidN5Record("日"), processedInFile);
        Assert.Contains("DUPLICATE_IN_DB", dbDup.Issues);
        Assert.Equal("Skipped", dbDup.Status);

        var firstInFile = validator.ProcessRecord(ValidN5Record("学"), processedInFile);
        var secondInFile = validator.ProcessRecord(ValidN5Record("学"), processedInFile);

        Assert.Equal("Published", firstInFile.Status);
        Assert.Contains("DUPLICATE_IN_FILE", secondInFile.Issues);
        Assert.Equal("Rejected", secondInFile.Status);
    }

    [Fact]
    public void Assigns_InReview_For_N4_And_Draft_For_N3_Or_Missing_Required_Fields()
    {
        var sources = ContentSourceLoader.Parse(ValidJson);
        var validator = new KanjiImportValidator(sources, ["学"], []);

        var n4 = ValidN5Record("校");
        n4.JlptLevel = 4;
        Assert.Equal("InReview", validator.ProcessRecord(n4, []).Status);

        var n3 = ValidN5Record("政");
        n3.JlptLevel = 3;
        Assert.Equal("Draft", validator.ProcessRecord(n3, []).Status);
    }

    [Fact]
    public void Parse_Defaults_Url_To_Empty_When_Omitted()
    {
        const string json = """
        [ { "id": "KANJIDIC2", "name": "KANJIDIC2", "licenseCheckedAt": "14-11-2026" } ]
        """;

        var sources = ContentSourceLoader.Parse(json);

        Assert.Single(sources);
        Assert.Equal("", sources[0].Url);
    }

    [Fact]
    public void SourceId_Lookup_Is_Case_Insensitive()
    {
        var sources = ContentSourceLoader.Parse(ValidJson);
        var validator = new KanjiImportValidator(sources, ["学"], []);

        var record = ValidN5Record(sourceId: "kanjidic2");
        var result = validator.ProcessRecord(record, []);

        Assert.DoesNotContain("LICENSE_MISSING", result.Issues);
        Assert.Equal("Published", result.Status);
    }
}
