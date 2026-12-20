using Renmei.Domain.Content;
using Renmei.Domain.Enums;
using Renmei.Domain.Exceptions;

namespace Renmei.Domain.Tests.Content;

public sealed class KanjiDomainTests
{
    private static readonly DateTime FixedNow = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    private static void AttachFullMedia(
        Kanji kanji,
        string imageUrl = "/media/n5/image/5b66.webp",
        string strokeAnimationUrl = "/media/n5/stroke/5b66.gif",
        string audioUrl = "/media/n5/audio/5b66-1.mp3")
    {
        kanji.UpdateContent(
            kanji.JlptLevel,
            strokeCount: 8,
            radical: "子",
            mnemonicVi: "Câu gợi nhớ",
            imageUrl: imageUrl,
            animationUrl: strokeAnimationUrl,
            audioUrl: audioUrl,
            sourceId: kanji.SourceId,
            by: kanji.CreatedBy,
            nowUtc: FixedNow);
    }

    [Fact]
    public void New_kanji_starts_in_Draft_status_version_1_with_expected_level_creator_and_createdAt()
    {
        var creatorId = Guid.NewGuid();
        var k = new Kanji("学", 5, 1, creatorId, FixedNow);

        Assert.Equal(KanjiStatus.Draft, k.Status);
        Assert.Equal(1, k.Version);
        Assert.Equal(5, k.JlptLevel);
        Assert.Equal("学", k.Character);
        Assert.Equal(creatorId, k.CreatedBy);
        Assert.Equal(FixedNow, k.CreatedAt);
        Assert.False(k.HasCompleteMedia);
        Assert.False(k.IsReadyForPublish);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(6)]
    public void Constructor_and_UpdateContent_throw_when_jlpt_level_out_of_range(int level)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new Kanji("学", level, 1, null, FixedNow));

        var valid = new Kanji("学", 5, 1, null, FixedNow);
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            valid.UpdateContent(level, 8, null, null, null, null, null, 1, null, FixedNow));
    }

    [Fact]
    public void UpdateContent_increments_version_when_Published_and_throws_when_Archived()
    {
        var published = new Kanji("学", 5, 1, null, FixedNow);
        typeof(Kanji).GetProperty(nameof(Kanji.Status))!.SetValue(published, KanjiStatus.Published);

        published.UpdateContent(
            5,
            8,
            "子",
            "Đã sửa",
            "/media/n5/image/5b66.webp",
            "/media/n5/stroke/5b66.mp4",
            "/media/n5/audio/5b66-1.mp3",
            1,
            null,
            FixedNow.AddHours(1));
        Assert.Equal(2, published.Version);

        var archived = new Kanji("旧", 5, 1, null, FixedNow);
        archived.Archive(null, FixedNow);

        var ex = Assert.Throws<DomainException>(() =>
            archived.UpdateContent(5, 8, "子", null, null, null, null, 1, null, FixedNow));

        Assert.Equal("kanji-not-editable", ex.Code);
    }

    [Fact]
    [Trait("Requirement", "FR-005")]
    [Trait("Requirement", "FR-010")]
    public void SubmitForReview_allows_missing_media_in_InReview_and_Publish_succeeds_once_all_media_and_Kana_readings_exist()
    {
        var k = new Kanji("学", 5, 1, null, FixedNow);
        k.ReplaceReadings([new KanjiReading(0, ReadingType.On, "ガク", "gaku")]);
        k.ReplaceMeanings([new KanjiMeaning(0, MeaningType.HanViet, "học")]);

        // Chữ thiếu media vẫn được chuyển Draft -> InReview bình thường
        var reviewerId = Guid.NewGuid();
        k.SubmitForReview(reviewerId, FixedNow.AddMinutes(5));
        Assert.Equal(KanjiStatus.InReview, k.Status);
        Assert.False(k.HasCompleteMedia);

        // Bổ sung đủ hình minh họa, GIF/ảnh động nét viết và âm thanh -> Publish thành công
        AttachFullMedia(k);
        Assert.True(k.HasCompleteMedia);
        Assert.True(k.IsReadyForPublish);

        k.Publish(reviewerId, FixedNow.AddMinutes(10));
        Assert.Equal(KanjiStatus.Published, k.Status);
        Assert.Equal(reviewerId, k.ReviewedBy);
        Assert.Equal(FixedNow.AddMinutes(10), k.PublishedAt);
        Assert.Equal(1, k.Version);
    }

    [Fact]
    [Trait("Requirement", "FR-005")]
    [Trait("Requirement", "FR-010")]
    public void Publish_rejects_Kanji_missing_any_required_media_or_valid_Kana_reading_and_keeps_status_InReview()
    {
        var reviewerId = Guid.NewGuid();

        // 1. Thiếu cả 3 media -> giữ nguyên InReview
        var missingAllMedia = new Kanji("木", 5, 1, null, FixedNow);
        missingAllMedia.ReplaceReadings([new KanjiReading(0, ReadingType.Kun, "き", "ki")]);
        missingAllMedia.ReplaceMeanings([new KanjiMeaning(0, MeaningType.HanViet, "mộc")]);
        missingAllMedia.SubmitForReview(reviewerId, FixedNow);

        var exAll = Assert.Throws<DomainException>(() => missingAllMedia.Publish(reviewerId, FixedNow.AddMinutes(1)));
        Assert.Equal("kanji-incomplete-content", exAll.Code);
        Assert.Equal(KanjiStatus.InReview, missingAllMedia.Status);
        Assert.Null(missingAllMedia.PublishedAt);

        // 2. Thiếu từng loại media riêng lẻ (MnemonicImageUrl / StrokeOrderAnimationUrl / AudioUrl) -> đều chặn Publish
        var missingCases = new (string? Image, string? Stroke, string? Audio, string ExpectedField)[]
        {
            (null, "/media/n5/stroke/6728.gif", "/media/n5/audio/6728.mp3", "mnemonicImageUrl"),
            ("/media/n5/image/6728.webp", "   ", "/media/n5/audio/6728.mp3", "strokeOrderAnimationUrl"),
            ("/media/n5/image/6728.webp", "/media/n5/stroke/6728.gif", null, "audioUrl")
        };

        foreach (var (img, stroke, audio, expectedField) in missingCases)
        {
            var card = new Kanji("木", 5, 1, null, FixedNow);
            card.ReplaceReadings([new KanjiReading(0, ReadingType.On, "モク", "moku")]);
            card.ReplaceMeanings([new KanjiMeaning(0, MeaningType.HanViet, "mộc")]);
            card.SubmitForReview(reviewerId, FixedNow);
            card.UpdateContent(5, 4, "木", "Cái cây", img, stroke, audio, 1, reviewerId, FixedNow);

            var ex = Assert.Throws<DomainException>(() => card.Publish(reviewerId, FixedNow.AddMinutes(2)));
            Assert.Equal("kanji-incomplete-content", ex.Code);
            Assert.Contains(expectedField, ex.Message, StringComparison.Ordinal);
            Assert.Equal(KanjiStatus.InReview, card.Status);
        }

        // 3. Có đủ 3 media nhưng phiên âm bị gán nhầm chữ Latin/Romaji thay vì Hiragana/Katakana -> chặn cả SubmitForReview lẫn Publish
        var badReadingCard = new Kanji("木", 5, 1, null, FixedNow);
        AttachFullMedia(badReadingCard);
        badReadingCard.ReplaceReadings([new KanjiReading(0, ReadingType.On, "moku", "moku")]);
        badReadingCard.ReplaceMeanings([new KanjiMeaning(0, MeaningType.HanViet, "mộc")]);

        var submitBadKana = Assert.Throws<DomainException>(() => badReadingCard.SubmitForReview(reviewerId, FixedNow));
        Assert.Equal("kanji-incomplete-content", submitBadKana.Code);
        Assert.Equal(KanjiStatus.Draft, badReadingCard.Status);

        typeof(Kanji).GetProperty(nameof(Kanji.Status))!.SetValue(badReadingCard, KanjiStatus.InReview);
        var publishBadKana = Assert.Throws<DomainException>(() => badReadingCard.Publish(reviewerId, FixedNow));
        Assert.Equal("kanji-incomplete-content", publishBadKana.Code);
        Assert.Equal(KanjiStatus.InReview, badReadingCard.Status);
    }

    [Theory]
    [Trait("Requirement", "FR-005")]
    [InlineData("ガク", true)]
    [InlineData("まな.ぶ", true)]
    [InlineData("ひと.つ", true)]
    [InlineData("-がい", true)]
    [InlineData("オー", true)]
    [InlineData("がっこう", true)]
    [InlineData("", false)]
    [InlineData("   ", false)]
    [InlineData("...", false)]
    [InlineData("ー", false)]
    [InlineData("gaku", false)]
    [InlineData("学", false)]
    [InlineData("ガク123", false)]
    public void KanjiPublishPolicy_IsValidKanaReading_validates_Hiragana_and_Katakana_strictly(string? raw, bool expected)
    {
        Assert.Equal(expected, KanjiPublishPolicy.IsValidKanaReading(raw));
    }

    [Fact]
    [Trait("Requirement", "FR-010")]
    public void Workflow_rejects_skipping_InReview_and_supports_ReturnToDraft_before_Publish()
    {
        var editorId = Guid.NewGuid();
        var adminId = Guid.NewGuid();
        var k = new Kanji("語", 5, 1, editorId, FixedNow);
        AttachFullMedia(k, "/media/n5/image/8a9e.webp", "/media/n5/stroke/8a9e.gif", "/media/n5/audio/8a9e.mp3");
        k.ReplaceReadings([new KanjiReading(0, ReadingType.On, "ゴ", "go")]);
        k.ReplaceMeanings([new KanjiMeaning(0, MeaningType.HanViet, "ngữ")]);

        // Không được nhảy cóc Draft -> Published hoặc gọi ReturnToDraft khi đang ở Draft
        var skipEx = Assert.Throws<DomainException>(() => k.Publish(adminId, FixedNow.AddMinutes(1)));
        Assert.Equal("kanji-invalid-status-transition", skipEx.Code);

        var draftReturnEx = Assert.Throws<DomainException>(() => k.ReturnToDraft(adminId, FixedNow.AddMinutes(1)));
        Assert.Equal("kanji-invalid-status-transition", draftReturnEx.Code);

        // Draft -> InReview
        k.SubmitForReview(editorId, FixedNow.AddMinutes(2));
        Assert.Equal(KanjiStatus.InReview, k.Status);

        // Đang InReview không thể SubmitForReview lần nữa
        var dupSubmitEx = Assert.Throws<DomainException>(() => k.SubmitForReview(editorId, FixedNow.AddMinutes(3)));
        Assert.Equal("kanji-invalid-status-transition", dupSubmitEx.Code);

        // InReview -> Draft (trả bài yêu cầu chỉnh sửa) -> InReview -> Published
        k.ReturnToDraft(adminId, FixedNow.AddMinutes(4));
        Assert.Equal(KanjiStatus.Draft, k.Status);
        Assert.Equal(adminId, k.ReviewedBy);

        k.SubmitForReview(editorId, FixedNow.AddMinutes(5));
        k.Publish(adminId, FixedNow.AddMinutes(6));
        Assert.Equal(KanjiStatus.Published, k.Status);
        Assert.Equal(1, k.Version);

        // Đã Published không thể Publish lại hoặc trả về Draft
        Assert.Throws<DomainException>(() => k.Publish(adminId, FixedNow.AddMinutes(7)));
        Assert.Throws<DomainException>(() => k.ReturnToDraft(adminId, FixedNow.AddMinutes(7)));
    }

    [Fact]
    public void SubmitForReview_throws_when_missing_readings_or_meanings()
    {
        var k = new Kanji("学", 5, 1, null, FixedNow);

        var ex = Assert.Throws<DomainException>(() => k.SubmitForReview(null, FixedNow));
        Assert.Equal("kanji-incomplete-content", ex.Code);
    }

    [Fact]
    public void Archive_is_idempotent()
    {
        var k = new Kanji("学", 5, 1, null, FixedNow);
        k.Archive(null, FixedNow);
        k.Archive(null, FixedNow.AddMinutes(1));

        Assert.Equal(KanjiStatus.Archived, k.Status);
    }

    [Fact]
    public void ReplaceReadings_replaces_existing_collection()
    {
        var k = new Kanji("学", 5, 1, null, FixedNow);
        k.ReplaceReadings([new KanjiReading(0, ReadingType.On, "ガク", "gaku")]);

        k.ReplaceReadings([new KanjiReading(0, ReadingType.Kun, "まな.ぶ", "manabu")]);

        Assert.Single(k.Readings);
        Assert.Equal("まな.ぶ", k.Readings.First().Reading);
    }
}
