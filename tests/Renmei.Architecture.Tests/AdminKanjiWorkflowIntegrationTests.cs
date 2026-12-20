using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Renmei.Application.Common;
using Renmei.Application.Features.Kanji;
using Renmei.Application.Features.KanjiAdmin;
using Renmei.Application.Features.Learning;
using Renmei.Architecture.Tests.Support;
using Renmei.Domain.Enums;
using Renmei.Domain.Users;
using Renmei.Infrastructure.Persistence;

namespace Renmei.Architecture.Tests;

public sealed class AdminKanjiWorkflowIntegrationTests
{
    private const string Password = "WorkflowAdmin#2026";

    [Fact]
    [Trait("Requirement", "FR-010")]
    [Trait("Requirement", "FR-005")]
    [Trait("Requirement", "NFR-002")]
    public async Task Admin_Kanji_API_workflow_enforces_Draft_to_InReview_to_Published_lifecycle_ETag_concurrency_and_learner_visibility()
    {
        await using var host = await TestWebApiHost.StartAsync();

        var admin = await host.SeedUserAsync("wf-admin@renmei.vn", Password, RoleIds.Admin);
        var editor = await host.SeedUserAsync("wf-editor@renmei.vn", Password, RoleIds.User, RoleIds.Editor);
        var learner = await host.SeedUserAsync("wf-learner@renmei.vn", Password, RoleIds.User);

        var adminAuth = await host.LoginAsync(admin.Email, Password);
        var editorAuth = await host.LoginAsync(editor.Email, Password);
        var learnerAuth = await host.LoginAsync(learner.Email, Password);

        // 1. Kiểm soát phân quyền RBAC trên API quản trị Kanji (Anonymous -> 401, Learner -> 403)
        Assert.Equal(HttpStatusCode.Unauthorized, (await host.Client.GetAsync("/api/v1/admin/kanji")).StatusCode);
        Assert.Equal(
            HttpStatusCode.Forbidden,
            (await host.Client.SendAsync(TestWebApiHost.WithBearer(HttpMethod.Get, "/api/v1/admin/kanji", learnerAuth.AccessToken))).StatusCode);

        // 2. Editor tạo bản nháp (Draft) ban đầu chưa có Readings/Meanings -> 201 Created + ETag mạnh
        var initialDraftReq = new SaveKanjiRequest(
            Character: "川",
            JlptLevel: 5,
            StrokeCount: 3,
            Radical: "川",
            MnemonicVi: "Ba dòng nước chảy song song tạo thành dòng sông",
            MnemonicImageUrl: "/media/n5/image/5ddd.webp",
            StrokeOrderAnimationUrl: null,
            AudioUrl: null,
            SourceId: null,
            Readings: [],
            Meanings: [],
            ExampleWords: []);

        using var createRes = await host.Client.SendAsync(TestWebApiHost.WithBearer(
            HttpMethod.Post,
            "/api/v1/admin/kanji",
            editorAuth.AccessToken,
            JsonContent.Create(initialDraftReq)));
        Assert.Equal(HttpStatusCode.Created, createRes.StatusCode);

        var etagDraft1 = createRes.Headers.ETag?.Tag;
        Assert.False(string.IsNullOrWhiteSpace(etagDraft1));
        var created = (await createRes.Content.ReadFromJsonAsync<KanjiAdminDetailDto>(TestWebApiHost.JsonOptions))!;
        Assert.Equal(KanjiStatus.Draft, created.Status);
        Assert.Equal(1, created.Version);
        Assert.Null(created.PublishedAt);
        var kanjiId = created.Id;

        // Học viên KHÔNG được nhìn thấy hoặc mở khóa học Kanji đang ở trạng thái Draft
        using var learnerGetDraft = await host.Client.SendAsync(TestWebApiHost.WithBearer(
            HttpMethod.Get,
            $"/api/v1/kanji/{kanjiId}",
            learnerAuth.AccessToken));
        Assert.Equal(HttpStatusCode.NotFound, learnerGetDraft.StatusCode);

        using var learnerStartDraft = await host.Client.SendAsync(TestWebApiHost.WithBearer(
            HttpMethod.Post,
            "/api/v1/learning/start",
            learnerAuth.AccessToken,
            JsonContent.Create(new StartLearningRequest([kanjiId]))));
        Assert.Equal(HttpStatusCode.NotFound, learnerStartDraft.StatusCode);

        // 3. Chặn nhảy cóc Draft -> Published (409 kanji-invalid-status-transition) & chặn gửi duyệt khi thiếu nội dung (400 kanji-incomplete-content)
        using var prematurePublish = await host.Client.SendAsync(TestWebApiHost.WithBearer(
            HttpMethod.Post,
            $"/api/v1/admin/kanji/{kanjiId}/publish",
            adminAuth.AccessToken,
            ifMatch: etagDraft1));
        Assert.Equal(HttpStatusCode.Conflict, prematurePublish.StatusCode);
        Assert.Equal(
            "kanji-invalid-status-transition",
            (await prematurePublish.Content.ReadFromJsonAsync<ProblemDetails>(TestWebApiHost.JsonOptions))!.Type);

        using var incompleteSubmit = await host.Client.SendAsync(TestWebApiHost.WithBearer(
            HttpMethod.Post,
            $"/api/v1/admin/kanji/{kanjiId}/submit-review",
            editorAuth.AccessToken,
            ifMatch: etagDraft1));
        Assert.Equal(HttpStatusCode.BadRequest, incompleteSubmit.StatusCode);
        Assert.Equal(
            "kanji-incomplete-content",
            (await incompleteSubmit.Content.ReadFromJsonAsync<ProblemDetails>(TestWebApiHost.JsonOptions))!.Type);

        // 4. Kiểm tra bắt buộc If-Match trên thao tác chuyển trạng thái (thiếu -> 428, ETag yếu -> 400)
        using var missingIfMatch = await host.Client.SendAsync(TestWebApiHost.WithBearer(
            HttpMethod.Post,
            $"/api/v1/admin/kanji/{kanjiId}/submit-review",
            editorAuth.AccessToken));
        Assert.Equal(HttpStatusCode.PreconditionRequired, missingIfMatch.StatusCode);

        using var weakIfMatch = await host.Client.SendAsync(TestWebApiHost.WithBearer(
            HttpMethod.Post,
            $"/api/v1/admin/kanji/{kanjiId}/submit-review",
            editorAuth.AccessToken,
            ifMatch: "W/\"AQIDBAUGBwg=\""));
        Assert.Equal(HttpStatusCode.BadRequest, weakIfMatch.StatusCode);

        // 5. Editor hoàn thiện đầy đủ Readings, Meanings, ExampleWords ở trạng thái Draft -> gửi duyệt (Draft -> InReview)
        var fullContentReq = initialDraftReq with
        {
            AudioUrl = "/media/n5/audio/5ddd.mp3",
            StrokeOrderAnimationUrl = "/media/n5/stroke/5ddd.mp4",
            Readings =
            [
                new SaveReadingRequest(ReadingType.Kun, "かわ", "kawa"),
                new SaveReadingRequest(ReadingType.On, "セン", "sen")
            ],
            Meanings =
            [
                new SaveMeaningRequest("vi", MeaningType.HanViet, "xuyên", 0),
                new SaveMeaningRequest("vi", MeaningType.Meaning, "con sông", 1)
            ],
            ExampleWords =
            [
                new SaveExampleWordRequest("川", "かわ", "dòng sông", "川の近くを歩きます。")
            ]
        };

        using var updateDraftRes = await host.Client.SendAsync(TestWebApiHost.WithBearer(
            HttpMethod.Put,
            $"/api/v1/admin/kanji/{kanjiId}",
            editorAuth.AccessToken,
            JsonContent.Create(fullContentReq),
            ifMatch: etagDraft1));
        Assert.Equal(HttpStatusCode.OK, updateDraftRes.StatusCode);
        var etagDraft2 = updateDraftRes.Headers.ETag!.Tag;
        Assert.NotEqual(etagDraft1, etagDraft2);

        // Dùng lại etagDraft1 đã cũ -> 412 Precondition Failed
        using var staleSubmitRes = await host.Client.SendAsync(TestWebApiHost.WithBearer(
            HttpMethod.Post,
            $"/api/v1/admin/kanji/{kanjiId}/submit-review",
            editorAuth.AccessToken,
            ifMatch: etagDraft1));
        Assert.Equal(HttpStatusCode.PreconditionFailed, staleSubmitRes.StatusCode);

        using var submitRes = await host.Client.SendAsync(TestWebApiHost.WithBearer(
            HttpMethod.Post,
            $"/api/v1/admin/kanji/{kanjiId}/submit-review",
            editorAuth.AccessToken,
            ifMatch: etagDraft2));
        Assert.Equal(HttpStatusCode.OK, submitRes.StatusCode);
        var etagInReview1 = submitRes.Headers.ETag!.Tag;
        var inReviewDto = (await submitRes.Content.ReadFromJsonAsync<KanjiAdminDetailDto>(TestWebApiHost.JsonOptions))!;
        Assert.Equal(KanjiStatus.InReview, inReviewDto.Status);
        Assert.Null(inReviewDto.PublishedAt);

        // Khi đang ở InReview: học viên vẫn KHÔNG thấy trên danh sách công khai, nhưng Admin lọc ?status=InReview thấy chính xác
        var learnerListWhileInReview = await (await host.Client.SendAsync(TestWebApiHost.WithBearer(
                HttpMethod.Get,
                "/api/v1/kanji?level=5",
                learnerAuth.AccessToken)))
            .Content.ReadFromJsonAsync<PagedResult<KanjiSummaryDto>>(TestWebApiHost.JsonOptions);
        Assert.DoesNotContain(learnerListWhileInReview!.Items, x => x.Id == kanjiId);

        var adminInReviewList = await (await host.Client.SendAsync(TestWebApiHost.WithBearer(
                HttpMethod.Get,
                "/api/v1/admin/kanji?status=InReview",
                adminAuth.AccessToken)))
            .Content.ReadFromJsonAsync<PagedResult<AdminKanjiSummaryDto>>(TestWebApiHost.JsonOptions);
        Assert.Contains(adminInReviewList!.Items, x => x.Id == kanjiId && x.Status == KanjiStatus.InReview);

        // 6. Admin trả bài từ InReview -> Draft để chỉnh sửa câu gợi nhớ, sau đó Editor gửi duyệt lại (Draft -> InReview)
        using var returnDraftRes = await host.Client.SendAsync(TestWebApiHost.WithBearer(
            HttpMethod.Post,
            $"/api/v1/admin/kanji/{kanjiId}/return-draft",
            adminAuth.AccessToken,
            JsonContent.Create(new ReturnDraftKanjiRequest("Làm rõ hơn hình ảnh gợi nhớ")),
            ifMatch: etagInReview1));
        Assert.Equal(HttpStatusCode.OK, returnDraftRes.StatusCode);
        var etagReturnedDraft = returnDraftRes.Headers.ETag!.Tag;
        var returnedDto = (await returnDraftRes.Content.ReadFromJsonAsync<KanjiAdminDetailDto>(TestWebApiHost.JsonOptions))!;
        Assert.Equal(KanjiStatus.Draft, returnedDto.Status);
        Assert.Equal(admin.Id, returnedDto.ReviewedBy);

        using var resubmitRes = await host.Client.SendAsync(TestWebApiHost.WithBearer(
            HttpMethod.Post,
            $"/api/v1/admin/kanji/{kanjiId}/submit-review",
            editorAuth.AccessToken,
            ifMatch: etagReturnedDraft));
        Assert.Equal(HttpStatusCode.OK, resubmitRes.StatusCode);
        var etagInReview2 = resubmitRes.Headers.ETag!.Tag;

        // 7. Admin bấm Publish (InReview -> Published) -> hiển thị ngay cho học viên, Version giữ nguyên = 1, chưa sinh revision
        using var publishRes = await host.Client.SendAsync(TestWebApiHost.WithBearer(
            HttpMethod.Post,
            $"/api/v1/admin/kanji/{kanjiId}/publish",
            adminAuth.AccessToken,
            ifMatch: etagInReview2));
        Assert.Equal(HttpStatusCode.OK, publishRes.StatusCode);
        var etagPublished = publishRes.Headers.ETag!.Tag;
        var publishedDto = (await publishRes.Content.ReadFromJsonAsync<KanjiAdminDetailDto>(TestWebApiHost.JsonOptions))!;

        Assert.Equal(KanjiStatus.Published, publishedDto.Status);
        Assert.Equal(1, publishedDto.Version);
        Assert.Equal(admin.Id, publishedDto.ReviewedBy);
        Assert.NotNull(publishedDto.ReviewedAt);
        Assert.NotNull(publishedDto.PublishedAt);

        // Gọi Publish lần thứ 2 trên thẻ đã Published -> 409 kanji-invalid-status-transition
        using var duplicatePublish = await host.Client.SendAsync(TestWebApiHost.WithBearer(
            HttpMethod.Post,
            $"/api/v1/admin/kanji/{kanjiId}/publish",
            adminAuth.AccessToken,
            ifMatch: etagPublished));
        Assert.Equal(HttpStatusCode.Conflict, duplicatePublish.StatusCode);

        // Học viên tra cứu và mở khóa học thẻ Kanji vừa xuất bản thành công
        using var learnerGetPublished = await host.Client.SendAsync(TestWebApiHost.WithBearer(
            HttpMethod.Get,
            $"/api/v1/kanji/{kanjiId}",
            learnerAuth.AccessToken));
        Assert.Equal(HttpStatusCode.OK, learnerGetPublished.StatusCode);
        var learnerDetail = (await learnerGetPublished.Content.ReadFromJsonAsync<KanjiDetailDto>(TestWebApiHost.JsonOptions))!;
        Assert.Equal("川", learnerDetail.Character);
        Assert.Equal(2, learnerDetail.Readings.Count);

        using var learnerStartPublished = await host.Client.SendAsync(TestWebApiHost.WithBearer(
            HttpMethod.Post,
            "/api/v1/learning/start",
            learnerAuth.AccessToken,
            JsonContent.Create(new StartLearningRequest([kanjiId]))));
        Assert.Equal(HttpStatusCode.OK, learnerStartPublished.StatusCode);

        // Xác minh CSDL không phát sinh KanjiRevisions trong luồng Draft -> InReview -> Published
        using var scope = host.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.Equal(0, await db.KanjiRevisions.CountAsync(r => r.KanjiId == kanjiId));
    }

    /// <summary>
    /// Kiểm thử tích hợp HTTP điều kiện xuất bản FR-005 AC-01 &amp; FR-010 AC-02:
    /// Chữ thiếu bất kỳ media nào (hình minh họa, GIF/ảnh động nét viết, âm thanh) hoặc phiên âm không phải Hiragana/Katakana
    /// bị chặn chuyển sang Published (giữ nguyên Draft/InReview), và chữ đã Published không thể bị xóa mất media.
    /// </summary>
    [Fact]
    [Trait("Requirement", "FR-005")]
    [Trait("Requirement", "FR-010")]
    public async Task Publish_and_Update_over_HTTP_enforce_media_and_Kana_reading_requirements_keeping_incomplete_cards_in_Draft_or_InReview()
    {
        await using var host = await TestWebApiHost.StartAsync();

        var admin = await host.SeedUserAsync("media-admin@renmei.vn", Password, RoleIds.Admin);
        var editor = await host.SeedUserAsync("media-editor@renmei.vn", Password, RoleIds.User, RoleIds.Editor);
        var learner = await host.SeedUserAsync("media-learner@renmei.vn", Password, RoleIds.User);

        var adminAuth = await host.LoginAsync(admin.Email, Password);
        var editorAuth = await host.LoginAsync(editor.Email, Password);
        var learnerAuth = await host.LoginAsync(learner.Email, Password);

        // 1. Gửi phiên âm không phải Hiragana/Katakana (chữ Latin "ki") -> bị chặn 400 ValidationProblemDetails ngay ở biên HTTP
        var badKanaReq = new SaveKanjiRequest(
            Character: "木",
            JlptLevel: 5,
            StrokeCount: 4,
            Radical: "木",
            MnemonicVi: "Thân cây có cành và rễ",
            MnemonicImageUrl: "/media/n5/image/6728.webp",
            StrokeOrderAnimationUrl: "/media/n5/stroke/6728.gif",
            AudioUrl: "/media/n5/audio/6728-1.mp3",
            SourceId: null,
            Readings: [new SaveReadingRequest(ReadingType.Kun, "ki", "ki")],
            Meanings: [new SaveMeaningRequest("vi", MeaningType.HanViet, "mộc", 0)],
            ExampleWords: [new SaveExampleWordRequest("木曜日", "もくようび", "thứ Năm", null)]);

        using (var badKanaRes = await host.Client.SendAsync(TestWebApiHost.WithBearer(
                   HttpMethod.Post,
                   "/api/v1/admin/kanji",
                   editorAuth.AccessToken,
                   JsonContent.Create(badKanaReq))))
        {
            Assert.Equal(HttpStatusCode.BadRequest, badKanaRes.StatusCode);
        }

        // 2. Tạo bản nháp có phiên âm Hiragana/Katakana hợp lệ nhưng thiếu GIF nét viết & âm thanh -> lưu Draft và gửi duyệt sang InReview thành công
        var noMediaReq = badKanaReq with
        {
            StrokeOrderAnimationUrl = null,
            AudioUrl = null,
            Readings =
            [
                new SaveReadingRequest(ReadingType.Kun, "き", "ki"),
                new SaveReadingRequest(ReadingType.On, "モク", "moku")
            ]
        };

        using var createDraftRes = await host.Client.SendAsync(TestWebApiHost.WithBearer(
            HttpMethod.Post,
            "/api/v1/admin/kanji",
            editorAuth.AccessToken,
            JsonContent.Create(noMediaReq)));
        Assert.Equal(HttpStatusCode.Created, createDraftRes.StatusCode);
        var etag1 = createDraftRes.Headers.ETag!.Tag;
        var kanjiId = (await createDraftRes.Content.ReadFromJsonAsync<KanjiAdminDetailDto>(TestWebApiHost.JsonOptions))!.Id;

        using var submitInReviewRes = await host.Client.SendAsync(TestWebApiHost.WithBearer(
            HttpMethod.Post,
            $"/api/v1/admin/kanji/{kanjiId}/submit-review",
            editorAuth.AccessToken,
            ifMatch: etag1));
        Assert.Equal(HttpStatusCode.OK, submitInReviewRes.StatusCode);
        var etag2 = submitInReviewRes.Headers.ETag!.Tag;

        // 3. Thử bấm Publish khi thiếu GIF nét viết & âm thanh -> trả 400 kanji-incomplete-content, chữ vẫn giữ ở InReview và ẩn với học viên
        using (var blockedPublishRes = await host.Client.SendAsync(TestWebApiHost.WithBearer(
                   HttpMethod.Post,
                   $"/api/v1/admin/kanji/{kanjiId}/publish",
                   adminAuth.AccessToken,
                   ifMatch: etag2)))
        {
            Assert.Equal(HttpStatusCode.BadRequest, blockedPublishRes.StatusCode);
            var problem = await blockedPublishRes.Content.ReadFromJsonAsync<ProblemDetails>(TestWebApiHost.JsonOptions);
            Assert.Equal("kanji-incomplete-content", problem!.Type);
            Assert.Contains("strokeOrderAnimationUrl", problem.Detail!, StringComparison.Ordinal);
            Assert.Contains("audioUrl", problem.Detail!, StringComparison.Ordinal);
        }

        using (var verifyStillInReview = await host.Client.SendAsync(TestWebApiHost.WithBearer(
                   HttpMethod.Get,
                   $"/api/v1/admin/kanji/{kanjiId}",
                   adminAuth.AccessToken)))
        {
            var detail = await verifyStillInReview.Content.ReadFromJsonAsync<KanjiAdminDetailDto>(TestWebApiHost.JsonOptions);
            Assert.Equal(KanjiStatus.InReview, detail!.Status);
        }

        using (var learnerCannotSee = await host.Client.SendAsync(TestWebApiHost.WithBearer(
                   HttpMethod.Get,
                   $"/api/v1/kanji/{kanjiId}",
                   learnerAuth.AccessToken)))
        {
            Assert.Equal(HttpStatusCode.NotFound, learnerCannotSee.StatusCode);
        }

        // 4. Bổ sung đủ hình minh họa (.webp), GIF nét viết (.gif) và âm thanh (.mp3) -> Publish thành công 200 OK
        var completeMediaReq = noMediaReq with
        {
            MnemonicImageUrl = "/media/n5/image/6728.webp",
            StrokeOrderAnimationUrl = "/media/n5/stroke/6728.gif",
            AudioUrl = "/media/n5/audio/6728-1.mp3"
        };

        using var attachMediaRes = await host.Client.SendAsync(TestWebApiHost.WithBearer(
            HttpMethod.Put,
            $"/api/v1/admin/kanji/{kanjiId}",
            editorAuth.AccessToken,
            JsonContent.Create(completeMediaReq),
            ifMatch: etag2));
        Assert.Equal(HttpStatusCode.OK, attachMediaRes.StatusCode);
        var etag3 = attachMediaRes.Headers.ETag!.Tag;

        using var publishOkRes = await host.Client.SendAsync(TestWebApiHost.WithBearer(
            HttpMethod.Post,
            $"/api/v1/admin/kanji/{kanjiId}/publish",
            adminAuth.AccessToken,
            ifMatch: etag3));
        Assert.Equal(HttpStatusCode.OK, publishOkRes.StatusCode);
        var etagPublished = publishOkRes.Headers.ETag!.Tag;

        // 5. Khi đã Published, cố tình PUT xóa mất MnemonicImageUrl -> bị chặn 400 kanji-incomplete-content, bảo toàn toàn vẹn thẻ cho học viên
        using (var stripPublishedMediaRes = await host.Client.SendAsync(TestWebApiHost.WithBearer(
                   HttpMethod.Put,
                   $"/api/v1/admin/kanji/{kanjiId}",
                   adminAuth.AccessToken,
                   JsonContent.Create(completeMediaReq with { MnemonicImageUrl = null }),
                   ifMatch: etagPublished)))
        {
            Assert.Equal(HttpStatusCode.BadRequest, stripPublishedMediaRes.StatusCode);
            var problem = await stripPublishedMediaRes.Content.ReadFromJsonAsync<ProblemDetails>(TestWebApiHost.JsonOptions);
            Assert.Equal("kanji-incomplete-content", problem!.Type);
        }

        using var learnerGetOk = await host.Client.SendAsync(TestWebApiHost.WithBearer(
            HttpMethod.Get,
            $"/api/v1/kanji/{kanjiId}",
            learnerAuth.AccessToken));
        Assert.Equal(HttpStatusCode.OK, learnerGetOk.StatusCode);
        var learnerCard = (await learnerGetOk.Content.ReadFromJsonAsync<KanjiDetailDto>(TestWebApiHost.JsonOptions))!;
        Assert.Equal("/media/n5/image/6728.webp", learnerCard.MnemonicImageUrl);
        Assert.Equal("/media/n5/stroke/6728.gif", learnerCard.StrokeOrderAnimationUrl);
        Assert.Equal("/media/n5/audio/6728-1.mp3", learnerCard.AudioUrl);
        Assert.Equal(2, learnerCard.Readings.Count);
    }
}
