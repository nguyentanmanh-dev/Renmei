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
        Kunyomi = ["まな.ぶ"],
        Examples = ["学生 (がくせい) - học sinh"],
        MnemonicImageUrl = "/media/n5/image/5b66.webp",
        StrokeOrderAnimationUrl = "/media/n5/stroke/5b66.gif",
        AudioUrl = "/media/n5/audio/5b66-1.mp3",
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
    public void Approved_N5_Missing_Any_Media_Stays_InReview_And_N3_Missing_Media_Stays_Draft()
    {
        var sources = ContentSourceLoader.Parse(ValidJson);
        var validator = new KanjiImportValidator(sources, ["学", "日", "月", "政"], []);

        // 1. N5 đã duyệt nhưng thiếu hình minh họa -> giữ InReview, không được Published
        var noImage = ValidN5Record("学");
        noImage.MnemonicImageUrl = "";
        var resNoImage = validator.ProcessRecord(noImage, []);
        Assert.Equal("InReview", resNoImage.Status);
        Assert.Contains("MEDIA_MISSING:mnemonic_image", resNoImage.Issues);

        // 2. N5 đã duyệt nhưng thiếu GIF / ảnh động nét viết -> giữ InReview
        var noStroke = ValidN5Record("日");
        noStroke.StrokeOrderAnimationUrl = "   ";
        var resNoStroke = validator.ProcessRecord(noStroke, []);
        Assert.Equal("InReview", resNoStroke.Status);
        Assert.Contains("MEDIA_MISSING:stroke_order_animation", resNoStroke.Issues);

        // 3. N5 đã duyệt nhưng thiếu âm thanh -> giữ InReview
        var noAudio = ValidN5Record("月");
        noAudio.AudioUrl = "";
        var resNoAudio = validator.ProcessRecord(noAudio, []);
        Assert.Equal("InReview", resNoAudio.Status);
        Assert.Contains("MEDIA_MISSING:audio", resNoAudio.Issues);

        // 4. N3 thiếu media vẫn giữ ở Draft
        var n3NoMedia = ValidN5Record("政");
        n3NoMedia.JlptLevel = 3;
        n3NoMedia.MnemonicImageUrl = "";
        n3NoMedia.StrokeOrderAnimationUrl = "";
        n3NoMedia.AudioUrl = "";
        Assert.Equal("Draft", validator.ProcessRecord(n3NoMedia, []).Status);
    }

    [Fact]
    public void Approved_N5_With_Missing_Or_Non_Kana_Readings_Stays_In_Draft()
    {
        var sources = ContentSourceLoader.Parse(ValidJson);
        var validator = new KanjiImportValidator(sources, ["学"], []);

        var nonKana = ValidN5Record("学");
        nonKana.Onyomi = ["gaku"];
        nonKana.Kunyomi = [];

        var res = validator.ProcessRecord(nonKana, []);
        Assert.Equal("Draft", res.Status);
        Assert.Contains("INVALID_FORMAT:readings", res.Issues);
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
