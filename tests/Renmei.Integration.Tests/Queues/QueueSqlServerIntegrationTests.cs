using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Renmei.Application.Features.Learning;
using Renmei.Application.Features.Placement;
using Renmei.Application.Features.Profile;
using Renmei.Domain.Content;
using Renmei.Domain.Learning;
using Renmei.Infrastructure.Persistence;
using Renmei.Integration.Tests.Infrastructure;

namespace Renmei.Integration.Tests.Queues;

[Collection(SqlServerIntegrationCollection.CollectionName)]
public sealed class QueueSqlServerIntegrationTests(SqlServerDatabaseFixture fixture)
{
    private const string StrongPassword = "RenmeiQueueUser#2026";
    private static readonly DateTimeOffset Day0Utc = new(2026, 12, 14, 8, 0, 0, TimeSpan.Zero);

    [Fact]
    [Trait("Category", "SqlServerIntegration")]
    [Trait("Requirement", "FR-002")]
    [Trait("Requirement", "FR-003")]
    [Trait("Requirement", "FR-004")]
    public async Task DailyQueue_and_StartLearning_enforce_level_lock_AC03_priority_order_and_AC02_completion_on_SqlServer()
    {
        await fixture.ResetDatabaseStateAsync(Day0Utc);

        var kanjiIds = await fixture.Factory.SeedPublishedKanjiBatchAsync(
            ("水", 5, "THỦY", "スイ"),
            ("木", 5, "MỘC", "モク"),
            ("金", 5, "KIM", "キン"),
            ("社", 4, "XÃ", "シャ"),
            ("会", 4, "HỘI", "カイ"),
            ("政", 3, "CHÍNH", "セイ"));

        var kN5Overdue = kanjiIds[0];
        var kN5Longer = kanjiIds[1];
        var kN5DueToday = kanjiIds[2];
        var kN4New1 = kanjiIds[3];
        var kN4New2 = kanjiIds[4];
        var kN3Locked = kanjiIds[5];

        // Seed thêm 1 chữ N5 ở trạng thái Draft trong SQL Server -> tuyệt đối không bao giờ lọt vào hàng đợi người học
        using (var draftScope = fixture.Factory.Services.CreateScope())
        {
            var db = draftScope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var sourceId = (await db.ContentSources.FirstAsync()).Id;
            db.Kanji.Add(new Kanji("草", 5, sourceId, null, Day0Utc.UtcDateTime));
            await db.SaveChangesAsync();
        }

        using var publicClient = fixture.Factory.CreateClient();
        var auth = await fixture.Factory.RegisterAndLoginAsync(
            publicClient,
            "queue.priority@renmei.vn",
            StrongPassword,
            timeZone: "UTC");

        using (var clientDay0 = fixture.Factory.CreateBearerClient(auth.AccessToken))
        {
            // 1. Học viên mới (mặc định N5) cố mở khóa chữ N3 -> 403 kanji-level-locked, 0 bản ghi tiến độ trong SQL Server
            using var lockedResp = await clientDay0.PostAsJsonAsync(
                "/api/v1/learning/start",
                new StartLearningRequest([kN3Locked]));
            Assert.Equal(HttpStatusCode.Forbidden, lockedResp.StatusCode);
            var lockedProblem = await lockedResp.Content.ReadFromJsonAsync<ProblemDetails>(RenmeiWebApplicationFactory.JsonOptions);
            Assert.Equal("kanji-level-locked", lockedProblem!.Type);

            // 2. Nâng cấp trình độ lên N4 và đặt mục tiêu 2 thẻ mới/ngày
            using var levelResp = await clientDay0.PutAsJsonAsync("/api/v1/me/level", new ChooseLevelRequest(4));
            Assert.Equal(HttpStatusCode.OK, levelResp.StatusCode);

            using var goalResp = await clientDay0.PatchAsJsonAsync("/api/v1/me", new UpdateProfileRequest(DailyNewCardGoal: 2));
            Assert.Equal(HttpStatusCode.OK, goalResp.StatusCode);

            // Ngày 0 (14/12): học kN5Overdue & kN5Longer -> cả hai hẹn ôn ngày 1 (15/12)
            Assert.Equal(
                HttpStatusCode.OK,
                (await clientDay0.PostAsJsonAsync("/api/v1/reviews", new ReviewRequest(Guid.NewGuid(), kN5Overdue, ReviewQuality.ButtonGood, 800))).StatusCode);
            Assert.Equal(
                HttpStatusCode.OK,
                (await clientDay0.PostAsJsonAsync("/api/v1/reviews", new ReviewRequest(Guid.NewGuid(), kN5Longer, ReviewQuality.ButtonGood, 800))).StatusCode);
        }

        // 3. Ngày 1 (15/12): chỉ ôn kN5Longer (lên Interval = 6 ngày -> hẹn 21/12) và ôn mới kN5DueToday (hẹn ngày 2 = 16/12);
        // bỏ trống kN5Overdue để sang ngày 2 nó trở thành thẻ quá hạn (Overdue)!
        fixture.Factory.Clock.SetUtcNow(Day0Utc.AddDays(1));
        var authDay1 = await fixture.Factory.LoginAsync(publicClient, "queue.priority@renmei.vn", StrongPassword);
        using (var clientDay1 = fixture.Factory.CreateBearerClient(authDay1.AccessToken))
        {
            Assert.Equal(
                HttpStatusCode.OK,
                (await clientDay1.PostAsJsonAsync("/api/v1/reviews", new ReviewRequest(Guid.NewGuid(), kN5Longer, ReviewQuality.ButtonGood, 800))).StatusCode);
            Assert.Equal(
                HttpStatusCode.OK,
                (await clientDay1.PostAsJsonAsync("/api/v1/reviews", new ReviewRequest(Guid.NewGuid(), kN5DueToday, ReviewQuality.ButtonGood, 800))).StatusCode);
        }

        // 4. Sang Ngày 2 (16/12): gọi GET /api/v1/queue/today kiểm chứng thứ tự ưu tiên chuẩn FR-004 AC-03:
        // Overdue (kN5Overdue) -> Review (kN5DueToday) -> New (2 chữ N4 theo hạn mức DailyNewCardGoal = 2, không nạp chữ N3 bị khóa)
        fixture.Factory.Clock.SetUtcNow(Day0Utc.AddDays(2));
        var authDay2 = await fixture.Factory.LoginAsync(publicClient, "queue.priority@renmei.vn", StrongPassword);
        using var clientDay2 = fixture.Factory.CreateBearerClient(authDay2.AccessToken);

        var day2Queue = await clientDay2.GetFromJsonAsync<DailyQueueDto>(
            "/api/v1/queue/today",
            RenmeiWebApplicationFactory.JsonOptions);
        Assert.NotNull(day2Queue);
        Assert.Equal(new DateOnly(2026, 12, 16), day2Queue.Date);
        Assert.Equal(2, day2Queue.ReviewCardsCount);
        Assert.Equal(2, day2Queue.NewCardsCount);
        Assert.Equal(0, day2Queue.CompletedToday);
        Assert.Equal(
            [QueueItemKind.Overdue, QueueItemKind.Review, QueueItemKind.New, QueueItemKind.New],
            day2Queue.Items.Select(i => i.Kind));
        Assert.Equal(
            [kN5Overdue, kN5DueToday, kN4New1, kN4New2],
            day2Queue.Items.Select(i => i.KanjiId));

        // 5. Chấm Nhớ (4) cho 1 thẻ mới (kN4New1) và chấm Quên (1) cho thẻ ôn đúng hạn (kN5DueToday) -> kiểm chứng FR-004 AC-02:
        // kN4New1 rút khỏi hàng đợi (NewCardsCount giảm 2 -> 1), kN5DueToday chuyển lên nhóm đầu Overdue, CompletedToday = 2
        Assert.Equal(
            HttpStatusCode.OK,
            (await clientDay2.PostAsJsonAsync("/api/v1/reviews", new ReviewRequest(Guid.NewGuid(), kN4New1, ReviewQuality.ButtonGood, 850))).StatusCode);
        Assert.Equal(
            HttpStatusCode.OK,
            (await clientDay2.PostAsJsonAsync("/api/v1/reviews", new ReviewRequest(Guid.NewGuid(), kN5DueToday, ReviewQuality.ButtonForgot, 1500))).StatusCode);

        var updatedDay2Queue = await clientDay2.GetFromJsonAsync<DailyQueueDto>(
            "/api/v1/queue/today",
            RenmeiWebApplicationFactory.JsonOptions);
        Assert.NotNull(updatedDay2Queue);
        Assert.Equal(1, updatedDay2Queue.NewCardsCount);
        Assert.Equal(2, updatedDay2Queue.ReviewCardsCount);
        Assert.Equal(2, updatedDay2Queue.CompletedToday);
        Assert.Equal(
            [QueueItemKind.Overdue, QueueItemKind.Overdue, QueueItemKind.New],
            updatedDay2Queue.Items.Select(i => i.Kind));
        Assert.Equal([kN5Overdue, kN5DueToday, kN4New2], updatedDay2Queue.Items.Select(i => i.KanjiId));

        using var verifyScope = fixture.Factory.Services.CreateScope();
        var verifyDb = verifyScope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var persistedQueue = await verifyDb.DailyQueues
            .AsNoTracking()
            .SingleAsync(q => q.UserId == auth.User.Id && q.Date == new DateOnly(2026, 12, 16));
        Assert.Equal(1, persistedQueue.NewCardsCount);
        Assert.Equal(2, persistedQueue.ReviewCardsCount);
        Assert.Equal(2, persistedQueue.CompletedCount);
    }

    [Fact]
    [Trait("Category", "SqlServerIntegration")]
    [Trait("Requirement", "FR-004")]
    public async Task TodayQueue_pauses_new_cards_under_heavy_overdue_backlog_and_recovers_after_batch_reviews_on_SqlServer()
    {
        await fixture.ResetDatabaseStateAsync(Day0Utc);

        var specs = Enumerable.Range(0, 20)
            .Select(i => (
                Character: char.ConvertFromUtf32(0x5100 + i),
                JlptLevel: 5,
                HanViet: $"HÁN_{i + 1}",
                KanaReading: "カン"))
            .ToArray();
        var allKanjiIds = await fixture.Factory.SeedPublishedKanjiBatchAsync(specs);

        using var publicClient = fixture.Factory.CreateClient();
        var auth = await fixture.Factory.RegisterAndLoginAsync(
            publicClient,
            "queue.backlog@renmei.vn",
            StrongPassword,
            timeZone: "UTC");

        using (var initClient = fixture.Factory.CreateBearerClient(auth.AccessToken))
        {
            // Đặt mục tiêu 4 thẻ mới/ngày; ngưỡng cứng tạm dừng thẻ mới là max(MinOverdueHardThreshold = 15, 3 * 4) = 15 thẻ quá hạn
            using var goalResp = await initClient.PatchAsJsonAsync("/api/v1/me", new UpdateProfileRequest(DailyNewCardGoal: 4));
            Assert.Equal(HttpStatusCode.OK, goalResp.StatusCode);

            // Ngày 0: ôn tập 15 thẻ đầu tiên (tất cả hẹn ôn Ngày 1)
            var seedReviews = allKanjiIds
                .Take(15)
                .Select(id => new ReviewRequest(Guid.NewGuid(), id, ReviewQuality.ButtonGood, 700))
                .ToList();
            using var seedBatchResp = await initClient.PostAsJsonAsync(
                "/api/v1/reviews/batch",
                new ReviewBatchRequest(seedReviews));
            Assert.Equal(HttpStatusCode.OK, seedBatchResp.StatusCode);
        }

        // Tua sang Ngày 4 (toàn bộ 15 thẻ đều quá hạn 3 ngày >= ngưỡng cứng 15) -> tạm dừng nạp thẻ mới (NewCardsCount = 0)
        fixture.Factory.Clock.SetUtcNow(Day0Utc.AddDays(4));
        var authDay4 = await fixture.Factory.LoginAsync(publicClient, "queue.backlog@renmei.vn", StrongPassword);
        using var clientDay4 = fixture.Factory.CreateBearerClient(authDay4.AccessToken);

        var throttledQueue = await clientDay4.GetFromJsonAsync<DailyQueueDto>(
            "/api/v1/queue/today",
            RenmeiWebApplicationFactory.JsonOptions);
        Assert.NotNull(throttledQueue);
        Assert.Equal(15, throttledQueue.ReviewCardsCount);
        Assert.Equal(0, throttledQueue.NewCardsCount);

        // Học viên ôn giải quyết 12 thẻ tồn đọng qua POST /api/v1/reviews/batch (còn lại 3 thẻ quá hạn < MinOverdueSoftThreshold = 5)
        var clearReviews = allKanjiIds
            .Take(12)
            .Select(id => new ReviewRequest(Guid.NewGuid(), id, ReviewQuality.ButtonGood, 750))
            .ToList();
        using var clearResp = await clientDay4.PostAsJsonAsync(
            "/api/v1/reviews/batch",
            new ReviewBatchRequest(clearReviews));
        Assert.Equal(HttpStatusCode.OK, clearResp.StatusCode);

        // Gọi lại GET /api/v1/queue/today -> tự động mở khóa bù đủ 4 thẻ mới cho hôm nay!
        var recoveredQueue = await clientDay4.GetFromJsonAsync<DailyQueueDto>(
            "/api/v1/queue/today",
            RenmeiWebApplicationFactory.JsonOptions);
        Assert.NotNull(recoveredQueue);
        Assert.Equal(3, recoveredQueue.ReviewCardsCount);
        Assert.Equal(4, recoveredQueue.NewCardsCount);
        Assert.Equal(12, recoveredQueue.CompletedToday);
    }
}
