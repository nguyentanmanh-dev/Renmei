using Microsoft.EntityFrameworkCore;
using Renmei.Application.Features.Kanji;
using Renmei.Application.Features.KanjiAdmin;
using Renmei.Application.Tests.Support;
using Renmei.Domain.Content;
using Renmei.Domain.Enums;

namespace Renmei.Application.Tests.Features.Kanji;

public sealed class AdminKanjiServiceTests
{
    private static async Task<ContentSource> SeedDefaultSourceAsync(TestDb db)
    {
        await using var seed = db.NewContext();
        var src = new ContentSource(AdminKanjiService.DefaultSourceName, "CC-BY-4.0", null, "Renmei Team");
        seed.ContentSources.Add(src);
        await seed.SaveChangesAsync();
        return src;
    }

    private static SaveKanjiRequest SampleRequest(
        string character = "学",
        int jlptLevel = 5,
        string? mnemonic = "Đứa trẻ dưới mái nhà đang học bài",
        string? imageUrl = null,
        string? animationUrl = null,
        string? audioUrl = null,
        int? sourceId = null) => new(
        Character: character,
        JlptLevel: jlptLevel,
        StrokeCount: 8,
        Radical: "子",
        MnemonicVi: mnemonic,
        MnemonicImageUrl: imageUrl,
        StrokeOrderAnimationUrl: animationUrl,
        AudioUrl: audioUrl,
        SourceId: sourceId,
        Readings: [new SaveReadingRequest(ReadingType.On, "ガク", "gaku")],
        Meanings: [new SaveMeaningRequest("vi", MeaningType.HanViet, "học", 0)],
        ExampleWords: [new SaveExampleWordRequest("学生", "がくせい", "học sinh", "私は学生です。")]);

    [Fact]
    [Trait("Requirement", "FR-010")]
    [Trait("Requirement", "FR-013")]
    public async Task CreateAsync_creates_draft_preserves_language_and_sentenceJa_and_records_audit_log()
    {
        var db = new TestDb();
        var src = await SeedDefaultSourceAsync(db);

        var req = SampleRequest() with
        {
            Meanings =
            [
                new SaveMeaningRequest("vi", MeaningType.HanViet, "học", 0),
                new SaveMeaningRequest("en", MeaningType.Meaning, "study; learning", 1)
            ]
        };

        await using var ctx = db.NewContext();
        var sut = new AdminKanjiService(ctx, new StubCurrentUser());
        var res = await sut.CreateAsync(req, CancellationToken.None);

        Assert.True(res.IsSuccess);
        Assert.NotNull(res.Value);
        Assert.Equal(KanjiStatus.Draft, res.Value.Status);
        Assert.Equal(1, res.Value.Version);
        Assert.Equal(src.Id, res.Value.SourceId);
        Assert.Single(res.Value.Readings);
        Assert.Equal(2, res.Value.Meanings.Count);
        Assert.Contains(res.Value.Meanings, m => m.Language == "en" && m.Text == "study; learning");
        Assert.Single(res.Value.ExampleWords);
        Assert.Equal("私は学生です。", res.Value.ExampleWords[0].SentenceJa);

        await using var auditCtx = db.NewContext();
        var audit = await auditCtx.AuditLogs.SingleAsync();
        Assert.Equal("CREATE_KANJI", audit.Action);
        Assert.Equal("Kanji", audit.EntityType);
        Assert.Equal(res.Value.Id.ToString(), audit.EntityId);
        Assert.Equal(StubCurrentUser.FixedUserId, audit.ActorUserId);
    }

    [Fact]
    [Trait("Requirement", "FR-010")]
    public async Task CreateAsync_returns_Duplicate_when_character_already_exists()
    {
        var db = new TestDb();
        await SeedDefaultSourceAsync(db);

        await using (var ctx1 = db.NewContext())
        {
            await new AdminKanjiService(ctx1, new StubCurrentUser()).CreateAsync(SampleRequest("学"), CancellationToken.None);
        }

        await using var ctx2 = db.NewContext();
        var dup = await new AdminKanjiService(ctx2, new StubCurrentUser()).CreateAsync(SampleRequest("学"), CancellationToken.None);

        Assert.Equal(KanjiError.Duplicate, dup.Error);
    }

    [Theory]
    [Trait("Requirement", "FR-010")]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("学生")]
    [InlineData("学 校")]
    public async Task CreateAsync_returns_Invalid_when_character_is_empty_whitespace_or_multiple_runes(string badChar)
    {
        var db = new TestDb();
        await SeedDefaultSourceAsync(db);

        await using var ctx = db.NewContext();
        var res = await new AdminKanjiService(ctx, new StubCurrentUser()).CreateAsync(SampleRequest(badChar), CancellationToken.None);

        Assert.Equal(KanjiError.Invalid, res.Error);
    }

    [Theory]
    [Trait("Requirement", "FR-010")]
    [InlineData(0)]
    [InlineData(6)]
    public async Task CreateAsync_returns_Invalid_when_jlpt_level_out_of_range(int invalidLevel)
    {
        var db = new TestDb();
        await SeedDefaultSourceAsync(db);

        await using var ctx = db.NewContext();
        var res = await new AdminKanjiService(ctx, new StubCurrentUser())
            .CreateAsync(SampleRequest(jlptLevel: invalidLevel), CancellationToken.None);

        Assert.Equal(KanjiError.Invalid, res.Error);
    }

    [Fact]
    [Trait("Requirement", "FR-010")]
    public async Task CreateAsync_returns_Invalid_for_unsafe_or_overlong_media_urls()
    {
        var db = new TestDb();
        await SeedDefaultSourceAsync(db);

        var overlongUrl = "https://cdn.renmei.vn/" + new string('a', 500);
        var badRequests = new[]
        {
            SampleRequest(imageUrl: "javascript:alert(1)"),
            SampleRequest(animationUrl: "data:text/html;base64,PHNjcmlwdD4="),
            SampleRequest(audioUrl: overlongUrl)
        };

        foreach (var req in badRequests)
        {
            await using var ctx = db.NewContext();
            var res = await new AdminKanjiService(ctx, new StubCurrentUser()).CreateAsync(req, CancellationToken.None);
            Assert.Equal(KanjiError.Invalid, res.Error);
        }
    }

    [Fact]
    [Trait("Requirement", "FR-010")]
    public async Task CreateAsync_returns_SourceMissing_when_default_source_is_not_seeded()
    {
        var db = new TestDb();

        await using var ctx = db.NewContext();
        var res = await new AdminKanjiService(ctx, new StubCurrentUser()).CreateAsync(SampleRequest(), CancellationToken.None);

        Assert.Equal(KanjiError.SourceMissing, res.Error);
    }

    [Fact]
    [Trait("Requirement", "FR-010")]
    public async Task UpdateAsync_with_matching_version_replaces_children_completely()
    {
        var db = new TestDb();
        await SeedDefaultSourceAsync(db);

        int id;
        byte[] seededVersion = [1, 2, 3, 4, 5, 6, 7, 8];

        await using (var seed = db.NewContext())
        {
            var k = KanjiBuilder.Create("学", level: 5, status: KanjiStatus.Draft, sourceId: 1, "học");
            k.SetRowVersion(seededVersion);
            k.ReplaceReadings([new KanjiReading(0, ReadingType.On, "ガク", "gaku")]);
            k.ReplaceExampleWords([new ExampleWord(0, "学生", "がくせい", "học sinh", sourceId: 1)]);
            seed.Kanji.Add(k);
            await seed.SaveChangesAsync();
            id = k.Id;
        }

        byte[] currentVersion;
        await using (var readCtx = db.NewContext())
        {
            var detail = await new AdminKanjiService(readCtx, new StubCurrentUser()).GetDetailAsync(id, CancellationToken.None);
            Assert.NotNull(detail);
            currentVersion = detail.RowVersion;
        }

        await using (var updateCtx = db.NewContext())
        {
            var updateReq = SampleRequest("学", jlptLevel: 4, mnemonic: "Đã cập nhật") with
            {
                Readings = [new SaveReadingRequest(ReadingType.Kun, "まな.ぶ", "manabu")],
                Meanings = [new SaveMeaningRequest("vi", MeaningType.Meaning, "học tập", 0)],
                ExampleWords = [new SaveExampleWordRequest("学校", "がっこう", "trường học", "学校へ行く。")]
            };

            var res = await new AdminKanjiService(updateCtx, new StubCurrentUser())
                .UpdateAsync(id, currentVersion, updateReq, CancellationToken.None);

            Assert.True(res.IsSuccess);
        }

        await using var verifyCtx = db.NewContext();
        var reloaded = await new AdminKanjiService(verifyCtx, new StubCurrentUser()).GetDetailAsync(id, CancellationToken.None);

        Assert.NotNull(reloaded);
        Assert.Equal(4, reloaded.JlptLevel);
        Assert.Equal(1, reloaded.Version);
        Assert.Equal("Đã cập nhật", reloaded.MnemonicVi);
        Assert.Single(reloaded.Readings);
        Assert.Equal("まな.ぶ", reloaded.Readings[0].Kana);
        Assert.Single(reloaded.Meanings);
        Assert.Equal("học tập", reloaded.Meanings[0].Text);
        Assert.Single(reloaded.ExampleWords);
        Assert.Equal("学校", reloaded.ExampleWords[0].Word);
        Assert.Equal("学校へ行く。", reloaded.ExampleWords[0].SentenceJa);
    }

    [Fact]
    [Trait("Requirement", "FR-010")]
    public async Task UpdateAsync_with_stale_version_fails_and_leaves_data_unchanged()
    {
        var db = new TestDb();
        int id;
        await using (var seed = db.NewContext())
        {
            var k = KanjiBuilder.Create("日", status: KanjiStatus.Draft);
            k.SetRowVersion([1, 2, 3, 4, 5, 6, 7, 8]);
            seed.Kanji.Add(k);
            await seed.SaveChangesAsync();
            id = k.Id;
        }

        await using (var ctx = db.NewContext())
        {
            var sut = new AdminKanjiService(ctx, new StubCurrentUser());
            var result = await sut.UpdateAsync(id, [9, 9, 9, 9, 9, 9, 9, 9], SampleRequest("日", mnemonic: "ĐÃ SỬA"), CancellationToken.None);
            Assert.Equal(KanjiError.PreconditionFailed, result.Error);
        }

        await using var check = db.NewContext();
        Assert.NotEqual("ĐÃ SỬA", (await check.Kanji.AsNoTracking().SingleAsync()).MnemonicVi);
    }

    [Fact]
    [Trait("Requirement", "FR-010")]
    public async Task SubmitReview_Publish_and_UpdatePublished_saves_revision_snapshot_and_increments_version()
    {
        var db = new TestDb();
        await SeedDefaultSourceAsync(db);

        int id;
        byte[] version = [1, 2, 3, 4, 5, 6, 7, 8];

        await using (var createCtx = db.NewContext())
        {
            var created = await new AdminKanjiService(createCtx, new StubCurrentUser())
                .CreateAsync(
                    SampleRequest(
                        "月",
                        mnemonic: "Phiên bản 1",
                        imageUrl: "/media/n5/image/6708.webp",
                        animationUrl: "/media/n5/stroke/6708.gif",
                        audioUrl: "/media/n5/audio/6708-1.mp3"),
                    CancellationToken.None);
            id = created.Value!.Id;
        }

        await using (var vCtx = db.NewContext())
        {
            var entity = await vCtx.Kanji.SingleAsync(k => k.Id == id);
            entity.SetRowVersion(version);
            await vCtx.SaveChangesAsync();
        }

        await using (var submitCtx = db.NewContext())
        {
            var submitRes = await new AdminKanjiService(submitCtx, new StubCurrentUser())
                .SubmitReviewAsync(id, version, CancellationToken.None);
            Assert.True(submitRes.IsSuccess);
            Assert.Equal(KanjiStatus.InReview, submitRes.Value!.Status);
        }

        await using (var pubCtx = db.NewContext())
        {
            var pubRes = await new AdminKanjiService(pubCtx, new StubCurrentUser())
                .PublishAsync(id, version, CancellationToken.None);
            Assert.True(pubRes.IsSuccess);
            Assert.Equal(KanjiStatus.Published, pubRes.Value!.Status);
            Assert.Equal(1, pubRes.Value.Version);
        }

        await using (var editPubCtx = db.NewContext())
        {
            var updateRes = await new AdminKanjiService(editPubCtx, new StubCurrentUser())
                .UpdateAsync(
                    id,
                    version,
                    SampleRequest(
                        "月",
                        mnemonic: "Phiên bản 2",
                        imageUrl: "/media/n5/image/6708.webp",
                        animationUrl: "/media/n5/stroke/6708.mp4",
                        audioUrl: "/media/n5/audio/6708-1.mp3"),
                    CancellationToken.None);

            Assert.True(updateRes.IsSuccess);
            Assert.Equal(KanjiStatus.Published, updateRes.Value!.Status);
            Assert.Equal(2, updateRes.Value.Version);
            Assert.Equal("Phiên bản 2", updateRes.Value.MnemonicVi);
        }

        await using var revCtx = db.NewContext();
        var revisions = await new AdminKanjiService(revCtx, new StubCurrentUser())
            .ListRevisionsAsync(id, CancellationToken.None);

        Assert.NotNull(revisions);
        Assert.Single(revisions);
        Assert.Equal(1, revisions[0].Version);
        Assert.Contains("Phiên bản 1", revisions[0].ContentJson);
    }

    [Fact]
    [Trait("Requirement", "FR-010")]
    public async Task UpdateAsync_returns_NotEditable_when_kanji_is_archived()
    {
        var db = new TestDb();
        await SeedDefaultSourceAsync(db);

        int id;
        byte[] version = [1, 2, 3, 4, 5, 6, 7, 8];
        await using (var seed = db.NewContext())
        {
            var k = KanjiBuilder.Create("日", status: KanjiStatus.Archived);
            k.SetRowVersion(version);
            seed.Kanji.Add(k);
            await seed.SaveChangesAsync();
            id = k.Id;
        }

        await using var ctx = db.NewContext();
        var res = await new AdminKanjiService(ctx, new StubCurrentUser())
            .UpdateAsync(id, version, SampleRequest("日"), CancellationToken.None);

        Assert.Equal(KanjiError.NotEditable, res.Error);
    }

    [Fact]
    [Trait("Requirement", "FR-010")]
    public async Task UpdateAsync_returns_Invalid_when_attempting_to_change_character()
    {
        var db = new TestDb();
        await SeedDefaultSourceAsync(db);

        int id;
        byte[] version = [1, 2, 3, 4, 5, 6, 7, 8];
        await using (var seed = db.NewContext())
        {
            var k = KanjiBuilder.Create("日", status: KanjiStatus.Draft);
            k.SetRowVersion(version);
            seed.Kanji.Add(k);
            await seed.SaveChangesAsync();
            id = k.Id;
        }

        await using var ctx = db.NewContext();
        var res = await new AdminKanjiService(ctx, new StubCurrentUser())
            .UpdateAsync(id, version, SampleRequest("月"), CancellationToken.None);

        Assert.Equal(KanjiError.Invalid, res.Error);
    }

    [Fact]
    [Trait("Requirement", "FR-010")]
    public async Task UpdateAsync_returns_NotFound_when_id_does_not_exist()
    {
        var db = new TestDb();

        await using var ctx = db.NewContext();
        var res = await new AdminKanjiService(ctx, new StubCurrentUser())
            .UpdateAsync(999999, [1, 2, 3, 4, 5, 6, 7, 8], SampleRequest("日"), CancellationToken.None);

        Assert.Equal(KanjiError.NotFound, res.Error);
    }

    [Fact]
    [Trait("Requirement", "FR-010")]
    public async Task ListAsync_returns_all_statuses_filters_accurately_and_paginates_without_duplicates()
    {
        var db = new TestDb();
        await using (var seed = db.NewContext())
        {
            seed.Kanji.AddRange(
                KanjiBuilder.Create("日", level: 5, status: KanjiStatus.Draft),
                KanjiBuilder.Create("月", level: 5, status: KanjiStatus.InReview),
                KanjiBuilder.Create("火", level: 4, status: KanjiStatus.Published),
                KanjiBuilder.Create("水", level: 3, status: KanjiStatus.Archived));

            for (var i = 0; i < 41; i++)
            {
                var syntheticChar = char.ConvertFromUtf32(0x4E00 + i);
                seed.Kanji.Add(KanjiBuilder.Create(syntheticChar, level: (i % 5) + 1, status: KanjiStatus.Draft));
            }

            await seed.SaveChangesAsync();
        }

        await using (var filterCtx = db.NewContext())
        {
            var sut = new AdminKanjiService(filterCtx, new StubCurrentUser());
            var all = await sut.ListAsync(new ListAdminKanjiRequest(), CancellationToken.None);
            var onlyArchived = await sut.ListAsync(new ListAdminKanjiRequest { Status = KanjiStatus.Archived }, CancellationToken.None);
            var level3 = await sut.ListAsync(new ListAdminKanjiRequest { Level = 3, Status = KanjiStatus.Archived }, CancellationToken.None);

            Assert.Equal(45, all.TotalItems);
            Assert.Equal(["水"], onlyArchived.Items.Select(x => x.Character));
            Assert.Single(level3.Items);
        }

        var seenIds = new List<int>();
        for (var page = 1; page <= 3; page++)
        {
            await using var pageCtx = db.NewContext();
            var r = await new AdminKanjiService(pageCtx, new StubCurrentUser())
                .ListAsync(new ListAdminKanjiRequest { Page = page, PageSize = 20 }, CancellationToken.None);
            seenIds.AddRange(r.Items.Select(x => x.Id));
        }

        Assert.Equal(45, seenIds.Count);
        Assert.Equal(45, seenIds.Distinct().Count());
    }

    [Fact]
    [Trait("Requirement", "FR-010")]
    public async Task ListAsync_sets_media_presence_flags_accurately()
    {
        var db = new TestDb();
        await using (var seed = db.NewContext())
        {
            var withMedia = KanjiBuilder.Create("学", level: 5, status: KanjiStatus.Draft);
            withMedia.UpdateContent(5, 8, "子", null, "https://cdn.renmei.vn/img.webp", null, "https://cdn.renmei.vn/a.mp3", 1, null);

            var withoutMedia = KanjiBuilder.Create("日", level: 5, status: KanjiStatus.Draft);

            seed.Kanji.AddRange(withMedia, withoutMedia);
            await seed.SaveChangesAsync();
        }

        await using var ctx = db.NewContext();
        var res = await new AdminKanjiService(ctx, new StubCurrentUser()).ListAsync(new ListAdminKanjiRequest(), CancellationToken.None);

        var first = res.Items.Single(x => x.Character == "学");
        var second = res.Items.Single(x => x.Character == "日");

        Assert.True(first.HasImage);
        Assert.False(first.HasStrokeAnimation);
        Assert.True(first.HasAudio);

        Assert.False(second.HasImage);
        Assert.False(second.HasStrokeAnimation);
        Assert.False(second.HasAudio);
    }

    [Fact]
    [Trait("Requirement", "FR-010")]
    public async Task ArchiveAsync_is_idempotent_hides_kanji_from_learner_api_and_rejects_stale_version()
    {
        var db = new TestDb();
        int id;
        byte[] version = [1, 2, 3, 4, 5, 6, 7, 8];

        await using (var seed = db.NewContext())
        {
            var k = KanjiBuilder.Create("火", level: 5, status: KanjiStatus.Published);
            k.SetRowVersion(version);
            seed.Kanji.Add(k);
            await seed.SaveChangesAsync();
            id = k.Id;
        }

        await using (var staleCtx = db.NewContext())
        {
            var staleRes = await new AdminKanjiService(staleCtx, new StubCurrentUser())
                .ArchiveAsync(id, [9, 9, 9, 9, 9, 9, 9, 9], CancellationToken.None);
            Assert.Equal(KanjiError.PreconditionFailed, staleRes.Error);
        }

        await using (var archiveCtx1 = db.NewContext())
        {
            var res1 = await new AdminKanjiService(archiveCtx1, new StubCurrentUser())
                .ArchiveAsync(id, version, CancellationToken.None);
            Assert.True(res1.IsSuccess);
            Assert.Equal(KanjiStatus.Archived, res1.Value!.Status);
        }

        await using (var archiveCtx2 = db.NewContext())
        {
            var res2 = await new AdminKanjiService(archiveCtx2, new StubCurrentUser())
                .ArchiveAsync(id, version, CancellationToken.None);
            Assert.True(res2.IsSuccess);
            Assert.Equal(KanjiStatus.Archived, res2.Value!.Status);
        }

        await using var learnerCtx = db.NewContext();
        var learnerSvc = new KanjiQueryService(learnerCtx);
        var detail = await learnerSvc.GetAsync(id, CancellationToken.None);
        var list = await learnerSvc.ListAsync(new ListKanjiRequest(), CancellationToken.None);

        Assert.Null(detail);
        Assert.Empty(list.Items);
    }

    [Fact]
    [Trait("Requirement", "FR-010")]
    public async Task Workflow_Draft_InReview_Published_enforces_transition_order_completeness_and_creates_zero_revisions_prior_to_post_publish_edits()
    {
        var db = new TestDb();
        await SeedDefaultSourceAsync(db);

        int id;
        byte[] version = [2, 4, 6, 8, 10, 12, 14, 16];

        // 1. Tạo bản nháp chưa có Readings/Meanings -> vẫn cho lưu Draft nhưng chặn SubmitReview với IncompleteContent
        await using (var createCtx = db.NewContext())
        {
            var draftOnlyReq = SampleRequest("山", mnemonic: "Ngọn núi ba đỉnh") with
            {
                Readings = [],
                Meanings = []
            };
            var created = await new AdminKanjiService(createCtx, new StubCurrentUser())
                .CreateAsync(draftOnlyReq, CancellationToken.None);
            Assert.True(created.IsSuccess);
            Assert.Equal(KanjiStatus.Draft, created.Value!.Status);
            id = created.Value.Id;
        }

        await using (var vCtx = db.NewContext())
        {
            var entity = await vCtx.Kanji.SingleAsync(k => k.Id == id);
            entity.SetRowVersion(version);
            await vCtx.SaveChangesAsync();
        }

        // Nhảy cóc Draft -> Publish bị từ chối InvalidStatusTransition
        await using (var skipCtx = db.NewContext())
        {
            var skipRes = await new AdminKanjiService(skipCtx, new StubCurrentUser())
                .PublishAsync(id, version, CancellationToken.None);
            Assert.Equal(KanjiError.InvalidStatusTransition, skipRes.Error);
        }

        // Gửi duyệt khi thiếu Readings/Meanings bị từ chối IncompleteContent
        await using (var incompleteCtx = db.NewContext())
        {
            var incRes = await new AdminKanjiService(incompleteCtx, new StubCurrentUser())
                .SubmitReviewAsync(id, version, CancellationToken.None);
            Assert.Equal(KanjiError.IncompleteContent, incRes.Error);
        }

        // 2. Bổ sung đủ Readings/Meanings ở Draft -> SubmitReview (InReview) -> ReturnToDraft (Draft) -> SubmitReview -> Publish
        await using (var fillCtx = db.NewContext())
        {
            var fillRes = await new AdminKanjiService(fillCtx, new StubCurrentUser())
                .UpdateAsync(id, version, SampleRequest("山", mnemonic: "Ngọn núi ba đỉnh hoàn chỉnh"), CancellationToken.None);
            Assert.True(fillRes.IsSuccess);
            Assert.Equal(KanjiStatus.Draft, fillRes.Value!.Status);
        }

        await using (var submit1Ctx = db.NewContext())
        {
            var s1 = await new AdminKanjiService(submit1Ctx, new StubCurrentUser())
                .SubmitReviewAsync(id, version, CancellationToken.None);
            Assert.True(s1.IsSuccess);
            Assert.Equal(KanjiStatus.InReview, s1.Value!.Status);
        }

        await using (var returnCtx = db.NewContext())
        {
            var ret = await new AdminKanjiService(returnCtx, new StubCurrentUser())
                .ReturnToDraftAsync(id, version, "Cần kiểm tra lại ví dụ câu", CancellationToken.None);
            Assert.True(ret.IsSuccess);
            Assert.Equal(KanjiStatus.Draft, ret.Value!.Status);
            Assert.Equal(StubCurrentUser.FixedUserId, ret.Value.ReviewedBy);
        }

        await using (var submit2Ctx = db.NewContext())
        {
            var s2 = await new AdminKanjiService(submit2Ctx, new StubCurrentUser())
                .SubmitReviewAsync(id, version, CancellationToken.None);
            Assert.True(s2.IsSuccess);
            Assert.Equal(KanjiStatus.InReview, s2.Value!.Status);
        }

        // Khi đang ở InReview nhưng vẫn thiếu 3 tệp media -> Publish bị chặn với IncompleteContent, giữ nguyên trạng thái InReview
        await using (var missingMediaPublishCtx = db.NewContext())
        {
            var blockedPub = await new AdminKanjiService(missingMediaPublishCtx, new StubCurrentUser())
                .PublishAsync(id, version, CancellationToken.None);
            Assert.Equal(KanjiError.IncompleteContent, blockedPub.Error);

            var stillInReview = await new AdminKanjiService(missingMediaPublishCtx, new StubCurrentUser())
                .GetDetailAsync(id, CancellationToken.None);
            Assert.Equal(KanjiStatus.InReview, stillInReview!.Status);
        }

        // Bổ sung đầy đủ hình minh họa, GIF nét viết, âm thanh ngay khi đang ở InReview -> Publish thành công
        await using (var attachMediaInReviewCtx = db.NewContext())
        {
            var mediaAttached = await new AdminKanjiService(attachMediaInReviewCtx, new StubCurrentUser())
                .UpdateAsync(
                    id,
                    version,
                    SampleRequest(
                        "山",
                        mnemonic: "Ngọn núi ba đỉnh hoàn chỉnh",
                        imageUrl: "/media/n5/image/5c71.webp",
                        animationUrl: "/media/n5/stroke/5c71.gif",
                        audioUrl: "/media/n5/audio/5c71-1.mp3"),
                    CancellationToken.None);
            Assert.True(mediaAttached.IsSuccess);
            Assert.Equal(KanjiStatus.InReview, mediaAttached.Value!.Status);
        }

        await using (var publishCtx = db.NewContext())
        {
            var pub = await new AdminKanjiService(publishCtx, new StubCurrentUser())
                .PublishAsync(id, version, CancellationToken.None);
            Assert.True(pub.IsSuccess);
            Assert.Equal(KanjiStatus.Published, pub.Value!.Status);
            Assert.Equal(1, pub.Value.Version);
            Assert.NotNull(pub.Value.PublishedAt);
        }

        // Suốt chu trình Draft -> InReview -> Published ban đầu chưa phát sinh bản ghi KanjiRevisions nào
        await using var verifyCtx = db.NewContext();
        Assert.Equal(0, await verifyCtx.KanjiRevisions.CountAsync(r => r.KanjiId == id));
    }

    [Fact]
    [Trait("Requirement", "FR-005")]
    [Trait("Requirement", "FR-010")]
    public async Task UpdateAsync_on_Published_Kanji_rejects_stripping_required_media_or_readings_without_creating_orphan_revision()
    {
        var db = new TestDb();
        await SeedDefaultSourceAsync(db);

        int id;
        byte[] version = [7, 7, 7, 7, 7, 7, 7, 7];

        await using (var createCtx = db.NewContext())
        {
            var created = await new AdminKanjiService(createCtx, new StubCurrentUser())
                .CreateAsync(
                    SampleRequest(
                        "木",
                        mnemonic: "Cái cây có tán và rễ",
                        imageUrl: "/media/n5/image/6728.webp",
                        animationUrl: "/media/n5/stroke/6728.gif",
                        audioUrl: "/media/n5/audio/6728-1.mp3"),
                    CancellationToken.None);
            id = created.Value!.Id;
        }

        await using (var vCtx = db.NewContext())
        {
            var entity = await vCtx.Kanji.SingleAsync(k => k.Id == id);
            entity.SetRowVersion(version);
            await vCtx.SaveChangesAsync();
        }

        await using (var submitCtx = db.NewContext())
        {
            Assert.True((await new AdminKanjiService(submitCtx, new StubCurrentUser()).SubmitReviewAsync(id, version, CancellationToken.None)).IsSuccess);
        }

        await using (var pubCtx = db.NewContext())
        {
            Assert.True((await new AdminKanjiService(pubCtx, new StubCurrentUser()).PublishAsync(id, version, CancellationToken.None)).IsSuccess);
        }

        // Thử gỡ mất AudioUrl hoặc Readings khi thẻ đang Published -> bị từ chối IncompleteContent, không sinh KanjiRevision mồ côi
        await using (var stripAudioCtx = db.NewContext())
        {
            var stripped = await new AdminKanjiService(stripAudioCtx, new StubCurrentUser())
                .UpdateAsync(
                    id,
                    version,
                    SampleRequest(
                        "木",
                        mnemonic: "Thử gỡ mất âm thanh",
                        imageUrl: "/media/n5/image/6728.webp",
                        animationUrl: "/media/n5/stroke/6728.gif",
                        audioUrl: null),
                    CancellationToken.None);

            Assert.Equal(KanjiError.IncompleteContent, stripped.Error);
        }

        await using (var stripReadingsCtx = db.NewContext())
        {
            var strippedReadings = await new AdminKanjiService(stripReadingsCtx, new StubCurrentUser())
                .UpdateAsync(
                    id,
                    version,
                    SampleRequest(
                        "木",
                        imageUrl: "/media/n5/image/6728.webp",
                        animationUrl: "/media/n5/stroke/6728.gif",
                        audioUrl: "/media/n5/audio/6728-1.mp3") with
                    {
                        Readings = []
                    },
                    CancellationToken.None);

            Assert.Equal(KanjiError.IncompleteContent, strippedReadings.Error);
        }

        await using var checkCtx = db.NewContext();
        var intact = await checkCtx.Kanji.AsNoTracking().Include(k => k.Readings).SingleAsync(k => k.Id == id);
        Assert.Equal(KanjiStatus.Published, intact.Status);
        Assert.Equal(1, intact.Version);
        Assert.Equal("/media/n5/audio/6728-1.mp3", intact.AudioUrl);
        Assert.Single(intact.Readings);
        Assert.Equal(0, await checkCtx.KanjiRevisions.CountAsync(r => r.KanjiId == id));
    }

    [Fact]
    [Trait("Requirement", "FR-010")]
    [Trait("Requirement", "FR-013")]
    public async Task Published_edits_accumulate_ordered_JSON_snapshots_and_RollbackToRevision_restores_content_preserves_prior_version_and_increments_version()
    {
        var db = new TestDb();
        await SeedDefaultSourceAsync(db);

        int id;
        byte[] rowVersion = [3, 3, 3, 3, 3, 3, 3, 3];

        var v1Request = SampleRequest(
            "火",
            jlptLevel: 5,
            mnemonic: "Ngọn lửa bùng cháy — bản v1",
            imageUrl: "/media/n5/image/706b-v1.webp",
            animationUrl: "/media/n5/stroke/706b-v1.gif",
            audioUrl: "/media/n5/audio/706b-v1.mp3") with
        {
            StrokeCount = 4,
            Radical = "火",
            Readings =
            [
                new SaveReadingRequest(ReadingType.On, "カ", "ka"),
                new SaveReadingRequest(ReadingType.Kun, "ひ", "hi")
            ],
            Meanings =
            [
                new SaveMeaningRequest("vi", MeaningType.HanViet, "HỎA", 0),
                new SaveMeaningRequest("vi", MeaningType.Meaning, "lửa", 1)
            ],
            ExampleWords =
            [
                new SaveExampleWordRequest("火曜日", "かようび", "thứ Ba", "明日は火曜日です。")
            ]
        };

        await using (var createCtx = db.NewContext())
        {
            var created = await new AdminKanjiService(createCtx, new StubCurrentUser())
                .CreateAsync(v1Request, CancellationToken.None);
            Assert.True(created.IsSuccess);
            id = created.Value!.Id;
        }

        await using (var rvCtx = db.NewContext())
        {
            var entity = await rvCtx.Kanji.SingleAsync(k => k.Id == id);
            entity.SetRowVersion(rowVersion);
            await rvCtx.SaveChangesAsync();
        }

        await using (var submitCtx = db.NewContext())
        {
            Assert.True((await new AdminKanjiService(submitCtx, new StubCurrentUser()).SubmitReviewAsync(id, rowVersion, CancellationToken.None)).IsSuccess);
        }

        await using (var pubCtx = db.NewContext())
        {
            var pub = await new AdminKanjiService(pubCtx, new StubCurrentUser()).PublishAsync(id, rowVersion, CancellationToken.None);
            Assert.True(pub.IsSuccess);
            Assert.Equal(1, pub.Value!.Version);
        }

        // Sửa lần 1 sau Publish (v1 -> v2): tự chụp v1 vào KanjiRevisions
        var v2Request = v1Request with
        {
            JlptLevel = 4,
            MnemonicVi = "Ngọn lửa — bản v2",
            Meanings = [new SaveMeaningRequest("vi", MeaningType.HanViet, "HỎA V2", 0)]
        };
        await using (var edit1Ctx = db.NewContext())
        {
            var res = await new AdminKanjiService(edit1Ctx, new StubCurrentUser())
                .UpdateAsync(id, rowVersion, v2Request, CancellationToken.None);
            Assert.True(res.IsSuccess);
            Assert.Equal(2, res.Value!.Version);
        }

        // Sửa lần 2 sau Publish (v2 -> v3): tự chụp v2 vào KanjiRevisions
        var v3Request = v2Request with
        {
            MnemonicVi = "Ngọn lửa — bản v3 (nhập nhầm)",
            Readings = [new SaveReadingRequest(ReadingType.On, "カ", "ka")],
            ExampleWords = [new SaveExampleWordRequest("花火", "はなび", "pháo hoa", "花火を見ます。")]
        };
        await using (var edit2Ctx = db.NewContext())
        {
            var res = await new AdminKanjiService(edit2Ctx, new StubCurrentUser())
                .UpdateAsync(id, rowVersion, v3Request, CancellationToken.None);
            Assert.True(res.IsSuccess);
            Assert.Equal(3, res.Value!.Version);
        }

        // Kiểm tra danh sách & tra cứu từng phiên bản
        await using (var revCtx = db.NewContext())
        {
            var svc = new AdminKanjiService(revCtx, new StubCurrentUser());
            var list = await svc.ListRevisionsAsync(id, CancellationToken.None);
            Assert.NotNull(list);
            Assert.Equal([2, 1], list.Select(r => r.Version));

            var rev1 = await svc.GetRevisionAsync(id, 1, CancellationToken.None);
            Assert.NotNull(rev1);
            Assert.Contains("Ngọn lửa bùng cháy — bản v1", rev1.ContentJson);
            Assert.Null(await svc.GetRevisionAsync(id, 99, CancellationToken.None));
        }

        // Rollback từ v3 về v1 -> tự chụp v3, khôi phục toàn bộ nội dung v1, tăng Version lên v4 và ghi ROLLBACK_KANJI
        await using (var rollback1Ctx = db.NewContext())
        {
            var rolledBack = await new AdminKanjiService(rollback1Ctx, new StubCurrentUser())
                .RollbackToRevisionAsync(id, 1, rowVersion, "Khôi phục về bản v1 chuẩn", CancellationToken.None);

            Assert.True(rolledBack.IsSuccess);
            Assert.Equal(KanjiStatus.Published, rolledBack.Value!.Status);
            Assert.Equal(4, rolledBack.Value.Version);
            Assert.Equal(5, rolledBack.Value.JlptLevel);
            Assert.Equal("Ngọn lửa bùng cháy — bản v1", rolledBack.Value.MnemonicVi);
            Assert.Equal("/media/n5/image/706b-v1.webp", rolledBack.Value.MnemonicImageUrl);
            Assert.Equal(2, rolledBack.Value.Readings.Count);
            Assert.Equal(2, rolledBack.Value.Meanings.Count);
            Assert.Contains(rolledBack.Value.Meanings, m => m.Text == "HỎA");
            Assert.Single(rolledBack.Value.ExampleWords);
            Assert.Equal("火曜日", rolledBack.Value.ExampleWords[0].Word);
        }

        // Lịch sử giờ có đủ [3, 2, 1] và ta có thể Rollback tiếp sang v3 (v4 -> v5, tự chụp v4!)
        await using (var rollback2Ctx = db.NewContext())
        {
            var svc = new AdminKanjiService(rollback2Ctx, new StubCurrentUser());
            var afterFirstRollback = await svc.ListRevisionsAsync(id, CancellationToken.None);
            Assert.Equal([3, 2, 1], afterFirstRollback!.Select(r => r.Version));

            var rolledToV3 = await svc.RollbackToRevisionAsync(id, 3, rowVersion, "Quay lại v3", CancellationToken.None);
            Assert.True(rolledToV3.IsSuccess);
            Assert.Equal(5, rolledToV3.Value!.Version);
            Assert.Equal("Ngọn lửa — bản v3 (nhập nhầm)", rolledToV3.Value.MnemonicVi);
            Assert.Equal("花火", rolledToV3.Value.ExampleWords[0].Word);
        }

        await using var auditCtx = db.NewContext();
        var revisionsFinal = await auditCtx.KanjiRevisions.Where(r => r.KanjiId == id).OrderByDescending(r => r.Version).ToListAsync();
        Assert.Equal([4, 3, 2, 1], revisionsFinal.Select(r => r.Version));

        var rollbackAudits = await auditCtx.AuditLogs.Where(a => a.Action == "ROLLBACK_KANJI").ToListAsync();
        Assert.Equal(2, rollbackAudits.Count);
        Assert.Contains("\"fromVersion\":3", rollbackAudits[0].DetailsJson, StringComparison.Ordinal);
        Assert.Contains("\"rolledBackToVersion\":1", rollbackAudits[0].DetailsJson, StringComparison.Ordinal);
        Assert.Contains("\"newVersion\":4", rollbackAudits[0].DetailsJson, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Requirement", "FR-010")]
    [Trait("Requirement", "FR-005")]
    public async Task RollbackToRevisionAsync_rejects_missing_stale_archived_corrupt_and_incomplete_snapshots_without_orphan_revisions()
    {
        var db = new TestDb();
        var source = await SeedDefaultSourceAsync(db);

        int id;
        byte[] rowVersion = [4, 4, 4, 4, 4, 4, 4, 4];

        await using (var createCtx = db.NewContext())
        {
            var created = await new AdminKanjiService(createCtx, new StubCurrentUser())
                .CreateAsync(
                    SampleRequest(
                        "水",
                        mnemonic: "Bản v1 hợp lệ",
                        imageUrl: "/media/n5/image/6c34.webp",
                        animationUrl: "/media/n5/stroke/6c34.gif",
                        audioUrl: "/media/n5/audio/6c34.mp3"),
                    CancellationToken.None);
            id = created.Value!.Id;
        }

        await using (var seedRevCtx = db.NewContext())
        {
            var entity = await seedRevCtx.Kanji.SingleAsync(k => k.Id == id);
            entity.SetRowVersion(rowVersion);
            await seedRevCtx.SaveChangesAsync();
        }

        await using (var pubCtx = db.NewContext())
        {
            var svc = new AdminKanjiService(pubCtx, new StubCurrentUser());
            Assert.True((await svc.SubmitReviewAsync(id, rowVersion, CancellationToken.None)).IsSuccess);
            Assert.True((await svc.PublishAsync(id, rowVersion, CancellationToken.None)).IsSuccess);
        }

        // Cố tình chèn 2 bản chụp lỗi: v90 JSON hỏng, v91 thiếu audioUrl (vi phạm FR-005 trên thẻ Published)
        await using (var badRevCtx = db.NewContext())
        {
            badRevCtx.KanjiRevisions.Add(new KanjiRevision(id, 90, "{not-valid-json", null, DateTime.UtcNow));
            badRevCtx.KanjiRevisions.Add(new KanjiRevision(
                id,
                91,
                $"{{\"id\":{id},\"character\":\"水\",\"jlptLevel\":5,\"version\":91,\"mnemonicImageUrl\":\"/a.webp\",\"strokeOrderAnimationUrl\":\"/a.gif\",\"audioUrl\":null,\"sourceId\":{source.Id},\"readings\":[{{\"type\":\"On\",\"kana\":\"スイ\"}}],\"meanings\":[{{\"language\":\"vi\",\"type\":\"HanViet\",\"text\":\"THỦY\",\"sortOrder\":0}}]}}",
                null,
                DateTime.UtcNow));
            await badRevCtx.SaveChangesAsync();
        }

        await using (var checkCtx = db.NewContext())
        {
            var svc = new AdminKanjiService(checkCtx, new StubCurrentUser());

            Assert.Equal(KanjiError.Invalid, (await svc.RollbackToRevisionAsync(id, 0, rowVersion, null, CancellationToken.None)).Error);
            Assert.Equal(KanjiError.NotFound, (await svc.RollbackToRevisionAsync(999999, 1, rowVersion, null, CancellationToken.None)).Error);
            Assert.Equal(KanjiError.PreconditionFailed, (await svc.RollbackToRevisionAsync(id, 90, [9, 9, 9, 9, 9, 9, 9, 9], null, CancellationToken.None)).Error);
            Assert.Equal(KanjiError.RevisionNotFound, (await svc.RollbackToRevisionAsync(id, 42, rowVersion, null, CancellationToken.None)).Error);
            Assert.Equal(KanjiError.CorruptRevisionSnapshot, (await svc.RollbackToRevisionAsync(id, 90, rowVersion, null, CancellationToken.None)).Error);
            Assert.Equal(KanjiError.IncompleteContent, (await svc.RollbackToRevisionAsync(id, 91, rowVersion, null, CancellationToken.None)).Error);
        }

        // Archive Kanji -> Rollback bị chặn NotEditable
        await using (var archiveCtx = db.NewContext())
        {
            var svc = new AdminKanjiService(archiveCtx, new StubCurrentUser());
            Assert.True((await svc.ArchiveAsync(id, rowVersion, CancellationToken.None)).IsSuccess);
            Assert.Equal(KanjiError.NotEditable, (await svc.RollbackToRevisionAsync(id, 91, rowVersion, null, CancellationToken.None)).Error);
        }

        // Không sinh bản chụp mồ côi nào ngoài 2 bản chụp đã seed ban đầu
        await using var finalCtx = db.NewContext();
        Assert.Equal(2, await finalCtx.KanjiRevisions.CountAsync(r => r.KanjiId == id));
    }
}
