using Renmei.Domain.Content;
using Renmei.Domain.Enums;
using Renmei.Domain.Exceptions;

namespace Renmei.Domain.Tests.Content;

public sealed class KanjiDomainTests
{
    private static readonly DateTime FixedNow = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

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

        published.UpdateContent(5, 8, "子", "Đã sửa", null, null, null, 1, null, FixedNow.AddHours(1));
        Assert.Equal(2, published.Version);

        var archived = new Kanji("旧", 5, 1, null, FixedNow);
        archived.Archive(null, FixedNow);

        var ex = Assert.Throws<DomainException>(() =>
            archived.UpdateContent(5, 8, "子", null, null, null, null, 1, null, FixedNow));

        Assert.Equal("kanji-not-editable", ex.Code);
    }

    [Fact]
    public void SubmitForReview_and_Publish_transition_Draft_to_InReview_to_Published()
    {
        var k = new Kanji("学", 5, 1, null, FixedNow);
        k.ReplaceReadings([new KanjiReading(0, ReadingType.On, "ガク", "gaku")]);
        k.ReplaceMeanings([new KanjiMeaning(0, MeaningType.HanViet, "học")]);

        var reviewerId = Guid.NewGuid();
        k.SubmitForReview(reviewerId, FixedNow.AddMinutes(5));
        Assert.Equal(KanjiStatus.InReview, k.Status);

        k.Publish(reviewerId, FixedNow.AddMinutes(10));
        Assert.Equal(KanjiStatus.Published, k.Status);
        Assert.Equal(reviewerId, k.ReviewedBy);
        Assert.Equal(FixedNow.AddMinutes(10), k.PublishedAt);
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
