using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Renmei.Application.Features.Kanji;
using Renmei.Application.Features.Learning;
using Renmei.Domain.Learning;
using Renmei.Infrastructure.Persistence;
using Renmei.Integration.Tests.Infrastructure;

namespace Renmei.Integration.Tests.Reviews;

[Collection(SqlServerIntegrationCollection.CollectionName)]
public sealed class ReviewSqlServerIntegrationTests(SqlServerDatabaseFixture fixture)
{
    private const string StrongPassword = "RenmeiReviewUser#2026";
    private static readonly DateTimeOffset Day0Utc = new(2026, 12, 10, 8, 0, 0, TimeSpan.Zero);

    [Fact]
    [Trait("Category", "SqlServerIntegration")]
    [Trait("Requirement", "FR-003")]
    [Trait("Requirement", "FR-005")]
    [Trait("Requirement", "FR-006")]
    public async Task PostReviews_executes_multi_day_SM2_schedule_overdue_bonus_Mastered_and_lapse_demotion_on_SqlServer()
    {
        await fixture.ResetDatabaseStateAsync(Day0Utc);

        var seededIds = await fixture.Factory.SeedPublishedKanjiBatchAsync(("日", 5, "NHẬT", "ニチ"));
        var kanjiId = seededIds[0];

        using var publicClient = fixture.Factory.CreateClient();
        var auth = await fixture.Factory.RegisterAndLoginAsync(
            publicClient,
            "sm2.lifecycle@renmei.vn",
            StrongPassword,
            timeZone: "Asia/Ho_Chi_Minh");

        // 1. Ngày 10/12 (Lần nhớ 1 - Nhớ = 4): Learning, Interval = 1 ngày, NextReviewDate = 2026-12-11, Streak = 1
        ReviewResultDto step1;
        using (var client1 = fixture.Factory.CreateBearerClient(auth.AccessToken))
        {
            using var resp1 = await client1.PostAsJsonAsync(
                "/api/v1/reviews",
                new ReviewRequest(Guid.NewGuid(), kanjiId, ReviewQuality.ButtonGood, 920));
            Assert.Equal(HttpStatusCode.OK, resp1.StatusCode);
            step1 = (await resp1.Content.ReadFromJsonAsync<ReviewResultDto>(RenmeiWebApplicationFactory.JsonOptions))!;
        }

        Assert.Equal(KanjiProgressState.Learning, step1.State);
        Assert.Equal(1, step1.IntervalDays);
        Assert.Equal(2.5, step1.EaseFactor);
        Assert.Equal(new DateOnly(2026, 12, 11), step1.NextReviewDate);
        Assert.Equal(1, step1.Streak!.CurrentStreak);
        Assert.True(step1.Streak.StreakIncreasedNow);

        // 2. Tua sang ngày 11/12 (Lần nhớ 2 - Nhớ = 4): Review, Interval = 6 ngày, NextReviewDate = 2026-12-17, Streak = 2
        fixture.Factory.Clock.SetUtcNow(Day0Utc.AddDays(1));
        var authDay1 = await fixture.Factory.LoginAsync(publicClient, "sm2.lifecycle@renmei.vn", StrongPassword);
        ReviewResultDto step2;
        using (var client2 = fixture.Factory.CreateBearerClient(authDay1.AccessToken))
        {
            using var resp2 = await client2.PostAsJsonAsync(
                "/api/v1/reviews",
                new ReviewRequest(Guid.NewGuid(), kanjiId, ReviewQuality.ButtonGood, 850));
            Assert.Equal(HttpStatusCode.OK, resp2.StatusCode);
            step2 = (await resp2.Content.ReadFromJsonAsync<ReviewResultDto>(RenmeiWebApplicationFactory.JsonOptions))!;
        }

        Assert.Equal(KanjiProgressState.Review, step2.State);
        Assert.Equal(6, step2.IntervalDays);
        Assert.Equal(new DateOnly(2026, 12, 17), step2.NextReviewDate);
        Assert.Equal(2, step2.Streak!.CurrentStreak);

        // 3. Tua sang ngày 21/12 (Ôn trễ N = 4 ngày so với lịch 17/12 — FR-003 AC-05 & AC-04):
        // Interval = round((6 + 4) * 2.5) = 25 >= 21 và Repetitions = 3 >= 3 -> thăng hạng thẳng lên Mastered!
        fixture.Factory.Clock.SetUtcNow(Day0Utc.AddDays(11));
        var authDay11 = await fixture.Factory.LoginAsync(publicClient, "sm2.lifecycle@renmei.vn", StrongPassword);
        using var client11 = fixture.Factory.CreateBearerClient(authDay11.AccessToken);

        ReviewResultDto step3;
        using (var resp3 = await client11.PostAsJsonAsync(
                   "/api/v1/reviews",
                   new ReviewRequest(Guid.NewGuid(), kanjiId, ReviewQuality.ButtonGood, 780)))
        {
            Assert.Equal(HttpStatusCode.OK, resp3.StatusCode);
            step3 = (await resp3.Content.ReadFromJsonAsync<ReviewResultDto>(RenmeiWebApplicationFactory.JsonOptions))!;
        }

        Assert.Equal(KanjiProgressState.Mastered, step3.State);
        Assert.Equal(25, step3.IntervalDays);
        Assert.Equal(new DateOnly(2027, 1, 15), step3.NextReviewDate);

        var kanjiDetail = await client11.GetFromJsonAsync<KanjiDetailDto>(
            $"/api/v1/kanji/{kanjiId}",
            RenmeiWebApplicationFactory.JsonOptions);
        Assert.Equal(KanjiProgressState.Mastered, kanjiDetail!.State);

        // 4. Bấm Quên (1) trên thẻ Mastered (FR-003 AC-02) -> tụt về Learning, Interval = 1, EF = 1.96, hẹn ôn lại ngay hôm nay
        ReviewResultDto step4;
        using (var resp4 = await client11.PostAsJsonAsync(
                   "/api/v1/reviews",
                   new ReviewRequest(Guid.NewGuid(), kanjiId, ReviewQuality.ButtonForgot, 1600)))
        {
            Assert.Equal(HttpStatusCode.OK, resp4.StatusCode);
            step4 = (await resp4.Content.ReadFromJsonAsync<ReviewResultDto>(RenmeiWebApplicationFactory.JsonOptions))!;
        }

        Assert.Equal(KanjiProgressState.Learning, step4.State);
        Assert.Equal(1, step4.IntervalDays);
        Assert.Equal(1.96, step4.EaseFactor, precision: 3);
        Assert.Equal(new DateOnly(2026, 12, 21), step4.NextReviewDate);
        Assert.Equal(1, step4.RemainingReview);

        // 5. Đối chiếu dữ liệu vật lý trong SQL Server: đúng 4 bản ghi bất biến ReviewLogs chuẩn UTC
        using var verifyScope = fixture.Factory.Services.CreateScope();
        var db = verifyScope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var logs = await db.ReviewLogs
            .AsNoTracking()
            .Where(r => r.UserId == auth.User.Id)
            .OrderBy(r => r.Id)
            .ToListAsync();

        Assert.Equal(4, logs.Count);
        Assert.Equal([0, 1, 6, 25], logs.Select(l => l.PrevInterval));
        Assert.Equal([1, 6, 25, 1], logs.Select(l => l.NewInterval));
        Assert.All(logs, l => Assert.Equal(DateTimeKind.Utc, l.ReviewedAt.Kind));

        // Kiểm chứng tính bất biến append-only của ReviewLogs khi cố xóa qua EF Core trên SQL Server
        var trackedLog = await db.ReviewLogs.FirstAsync(r => r.UserId == auth.User.Id);
        db.ReviewLogs.Remove(trackedLog);
        await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
    }

    [Fact]
    [Trait("Category", "SqlServerIntegration")]
    [Trait("Requirement", "FR-003")]
    [Trait("Requirement", "NFR-003")]
    public async Task PostReviews_concurrent_burst_and_offline_Batch_are_idempotent_on_SqlServer_unique_ClientEventId()
    {
        await fixture.ResetDatabaseStateAsync(Day0Utc);

        var kanjiIds = await fixture.Factory.SeedPublishedKanjiBatchAsync(
            ("月", 5, "NGUYỆT", "ゲツ"),
            ("火", 5, "HỎA", "カ"));
        var kanjiA = kanjiIds[0];
        var kanjiB = kanjiIds[1];

        using var publicClient = fixture.Factory.CreateClient();
        var auth = await fixture.Factory.RegisterAndLoginAsync(publicClient, "sm2.concurrent@renmei.vn", StrongPassword);

        var sharedEventId = Guid.NewGuid();

        // 1. Bắn đồng thời 8 request HTTP cùng ClientEventId vào SQL Server (IX_ReviewLogs_ClientEventId)
        var concurrentTasks = Enumerable.Range(0, 8)
            .Select(async _ =>
            {
                using var parallelClient = fixture.Factory.CreateBearerClient(auth.AccessToken);
                using var resp = await parallelClient.PostAsJsonAsync(
                    "/api/v1/reviews",
                    new ReviewRequest(sharedEventId, kanjiA, ReviewQuality.ButtonEasy, 640));
                Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
                return (await resp.Content.ReadFromJsonAsync<ReviewResultDto>(RenmeiWebApplicationFactory.JsonOptions))!;
            })
            .ToArray();

        var burstResults = await Task.WhenAll(concurrentTasks);
        Assert.All(burstResults, r =>
        {
            Assert.Equal(kanjiA, r.KanjiId);
            Assert.Equal(1, r.IntervalDays);
            Assert.Equal(2.6, r.EaseFactor, precision: 3);
        });
        Assert.Contains(burstResults, r => !r.Duplicate);
        Assert.Contains(burstResults, r => r.Duplicate);

        // 2. Tái sử dụng cùng ClientEventId cho chữ Kanji khác -> bị chặn 409 review-client-event-conflict
        using var client = fixture.Factory.CreateBearerClient(auth.AccessToken);
        using (var conflictResp = await client.PostAsJsonAsync(
                   "/api/v1/reviews",
                   new ReviewRequest(sharedEventId, kanjiB, ReviewQuality.ButtonGood, 700)))
        {
            Assert.Equal(HttpStatusCode.Conflict, conflictResp.StatusCode);
            var problem = await conflictResp.Content.ReadFromJsonAsync<ProblemDetails>(RenmeiWebApplicationFactory.JsonOptions);
            Assert.Equal("review-client-event-conflict", problem!.Type);
        }

        // 3. Đồng bộ lô ngoại tuyến POST /api/v1/reviews/batch (gồm 1 event đã lưu + 2 event nối tiếp trên kanjiB)
        var batchEventB1 = Guid.NewGuid();
        var batchEventB2 = Guid.NewGuid();
        using var batchResp = await client.PostAsJsonAsync(
            "/api/v1/reviews/batch",
            new ReviewBatchRequest(
            [
                new ReviewRequest(sharedEventId, kanjiA, ReviewQuality.ButtonEasy, 640),
                new ReviewRequest(batchEventB1, kanjiB, ReviewQuality.ButtonForgot, 1400),
                new ReviewRequest(batchEventB2, kanjiB, ReviewQuality.ButtonGood, 900)
            ]));
        Assert.Equal(HttpStatusCode.OK, batchResp.StatusCode);
        var batchResult = (await batchResp.Content.ReadFromJsonAsync<ReviewBatchResultDto>(RenmeiWebApplicationFactory.JsonOptions))!;

        Assert.Equal(3, batchResult.Results.Count);
        Assert.True(batchResult.Results[0].Duplicate);
        Assert.False(batchResult.Results[1].Duplicate);
        Assert.False(batchResult.Results[2].Duplicate);
        Assert.Equal(KanjiProgressState.Learning, batchResult.Results[2].State);
        Assert.Equal(1, batchResult.Results[2].IntervalDays);

        // Xác minh bảng ReviewLogs trong SQL Server chỉ có đúng 3 dòng (1 cho kanjiA + 2 cho kanjiB)
        using var scope = fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.Equal(3, await db.ReviewLogs.CountAsync(r => r.UserId == auth.User.Id));

        var progressA = await db.UserKanjiProgress.AsNoTracking().SingleAsync(p => p.UserId == auth.User.Id && p.KanjiId == kanjiA);
        Assert.Equal(1, progressA.Repetitions);
        Assert.Equal(1, progressA.IntervalDays);
    }
}
