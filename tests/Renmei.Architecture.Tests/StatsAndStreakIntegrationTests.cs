using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Renmei.Application.Features.Learning;
using Renmei.Application.Features.Stats;
using Renmei.Architecture.Tests.Support;
using Renmei.Domain.Content;
using Renmei.Domain.Enums;
using Renmei.Domain.Learning;
using Renmei.Domain.Users;
using Renmei.Infrastructure.Persistence;
using Renmei.WebApi.Controllers;

namespace Renmei.Architecture.Tests;

public sealed class StatsAndStreakIntegrationTests
{
    private sealed class MutableTimeProvider(DateTimeOffset initialUtcNow) : TimeProvider
    {
        public DateTimeOffset CurrentUtcNow { get; set; } = initialUtcNow;
        public override DateTimeOffset GetUtcNow() => CurrentUtcNow;
    }

    private sealed class FakeStatsService : IStatsService
    {
        public StatsResult<StatsSummaryDto> NextResult { get; set; } = new(
            new StatsSummaryDto(
                RecallRate7d: 0.8,
                LearnedCount: 10,
                MasteredCount: 2,
                ReviewsToday: 5,
                ByLevel: [new LevelProgressDto(5, 10, 2, 80)],
                Streak: new StreakStatusDto(3, 5, 3, new DateOnly(2026, 12, 19), false)));

        public Task<StatsResult<StatsSummaryDto>> GetSummaryAsync(CancellationToken ct = default)
            => Task.FromResult(NextResult);
    }

    private sealed class FakeStreakService : IStreakService
    {
        public StatsResult<StreakStatusDto> NextResult { get; set; } = new(
            new StreakStatusDto(3, 5, 3, new DateOnly(2026, 12, 19), false));

        public Task<StatsResult<StreakStatusDto>> GetStreakAsync(CancellationToken ct = default)
            => Task.FromResult(NextResult);
    }

    private static async Task<int> SeedKanjiAsync(
        TestWebApiHost host,
        string character,
        int level,
        KanjiStatus status,
        string hanViet)
    {
        using var scope = host.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        var kanji = new Kanji(character, level, 1, null, new DateTime(2026, 11, 1, 0, 0, 0, DateTimeKind.Utc));
        typeof(Kanji).GetProperty(nameof(Kanji.Status))!.SetValue(kanji, status);
        kanji.ReplaceReadings([new KanjiReading(0, ReadingType.On, "ニチ", "nichi", isPrimary: true, sortOrder: 0)]);
        kanji.ReplaceMeanings([new KanjiMeaning(0, MeaningType.HanViet, hanViet, isPrimary: true, sortOrder: 0)]);
        kanji.ReplaceExampleWords([new ExampleWord(0, character, "にち", hanViet, 1, level, null, 0, null)]);

        db.Kanji.Add(kanji);
        await db.SaveChangesAsync();
        return kanji.Id;
    }

    /// <summary>
    /// Kiểm thử tích hợp HTTP toàn luồng cho API Thống kê (GET /api/v1/stats/summary) và Chuỗi ngày học (GET /api/v1/streak):
    /// tỷ lệ nhớ 7 ngày &amp; toàn thời gian, streak + StreakFreeze khi bỏ lỡ ngày học, và tiến độ theo từng cấp độ JLPT N5..N1.
    /// </summary>
    [Fact]
    [Trait("Requirement", "FR-003")]
    [Trait("Requirement", "FR-004")]
    [Trait("Requirement", "FR-006")]
    [Trait("Requirement", "NFR-002")]
    public async Task StatsSummary_and_Streak_endpoints_track_recall_rate_streak_freeze_and_JLPT_level_progress_end_to_end_over_HTTP()
    {
        var clock = new MutableTimeProvider(new DateTimeOffset(2026, 12, 10, 9, 0, 0, TimeSpan.Zero));
        await using var host = await TestWebApiHost.StartAsync(clock: clock);

        var learner = await host.SeedUserWithTimeZoneAsync(
            "stats-http@renmei.vn",
            "StrongPassword#2026",
            "Asia/Ho_Chi_Minh",
            RoleIds.User);

        using (var configScope = host.Services.CreateScope())
        {
            var db = configScope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var trackedUser = await db.Users.FindAsync(learner.Id);
            Assert.NotNull(trackedUser);
            trackedUser.SetCurrentLevel(4);
            trackedUser.SetDailyNewCardGoal(2);
            await db.SaveChangesAsync();
        }

        // Seed 3 chữ N5 Published + 1 chữ N5 Draft (không tính) + 2 chữ N4 Published
        var n5K1 = await SeedKanjiAsync(host, "日", level: 5, KanjiStatus.Published, "nhật");
        var n5K2 = await SeedKanjiAsync(host, "月", level: 5, KanjiStatus.Published, "nguyệt");
        _ = await SeedKanjiAsync(host, "火", level: 5, KanjiStatus.Published, "hỏa");
        _ = await SeedKanjiAsync(host, "草", level: 5, KanjiStatus.Draft, "thảo");
        var n4K1 = await SeedKanjiAsync(host, "会", level: 4, KanjiStatus.Published, "hội");
        _ = await SeedKanjiAsync(host, "社", level: 4, KanjiStatus.Published, "xã");

        // 1. Gọi không có JWT -> 401 Unauthorized trên cả 2 endpoint
        using (var unauthStats = await host.Client.GetAsync("/api/v1/stats/summary"))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, unauthStats.StatusCode);
        }

        using (var unauthStreak = await host.Client.GetAsync("/api/v1/streak"))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, unauthStreak.StatusCode);
        }

        var wallNow = DateTime.UtcNow;
        var token = host.CreateCustomAccessToken(learner.Id, wallNow.AddMinutes(-1), wallNow.AddHours(1), RoleNames.User);

        // 2. Mở GET /api/v1/queue/today nạp tự động 2 thẻ mới chưa học -> GET /api/v1/stats/summary vẫn báo learnedCount = 0
        using (var initQueue = await host.Client.SendAsync(TestWebApiHost.WithBearer(HttpMethod.Get, "/api/v1/queue/today", token)))
        {
            Assert.Equal(HttpStatusCode.OK, initQueue.StatusCode);
        }

        using (var initStatsResp = await host.Client.SendAsync(TestWebApiHost.WithBearer(HttpMethod.Get, "/api/v1/stats/summary", token)))
        {
            Assert.Equal(HttpStatusCode.OK, initStatsResp.StatusCode);
            var initStats = await initStatsResp.Content.ReadFromJsonAsync<StatsSummaryDto>(TestWebApiHost.JsonOptions);
            Assert.NotNull(initStats);
            Assert.Equal(0.0, initStats.RecallRate7d);
            Assert.Equal(0, initStats.LearnedCount);
            Assert.Equal(0, initStats.MasteredCount);
            Assert.Equal(0, initStats.ReviewsToday);
            Assert.Equal(0, initStats.Streak.CurrentStreak);
            Assert.Equal(3, initStats.Streak.StreakFreezeCount);
            Assert.Equal([5, 4, 3, 2, 1], initStats.ByLevel.Select(x => x.Level));
            Assert.Equal(3, initStats.ByLevel[0].Total); // N5 chỉ đếm 3 chữ Published, bỏ qua chữ Draft
            Assert.Equal(2, initStats.ByLevel[1].Total); // N4 có 2 chữ Published
        }

        // 3. Ngày 10/12 (ngoài cửa sổ 7 ngày khi tới ngày 19/12): ôn n5K1 lần 1 (Nhớ) -> streak = 1
        using (var revDay10 = await host.Client.SendAsync(TestWebApiHost.WithBearer(
                   HttpMethod.Post,
                   "/api/v1/reviews",
                   token,
                   JsonContent.Create(new ReviewRequest(Guid.NewGuid(), n5K1, ReviewQuality.ButtonGood, 800)))))
        {
            Assert.Equal(HttpStatusCode.OK, revDay10.StatusCode);
            var body = await revDay10.Content.ReadFromJsonAsync<ReviewResultDto>(TestWebApiHost.JsonOptions);
            Assert.Equal(1, body!.Streak!.CurrentStreak);
            Assert.True(body.Streak.StreakIncreasedNow);
        }

        // 4. Ngày 11/12: ôn n5K1 lần 2 (Dễ -> Interval = 6 ngày, EF = 2.6) -> streak = 2
        clock.CurrentUtcNow = new DateTimeOffset(2026, 12, 11, 9, 0, 0, TimeSpan.Zero);
        using (var revDay11 = await host.Client.SendAsync(TestWebApiHost.WithBearer(
                   HttpMethod.Post,
                   "/api/v1/reviews",
                   token,
                   JsonContent.Create(new ReviewRequest(Guid.NewGuid(), n5K1, ReviewQuality.ButtonEasy, 750)))))
        {
            Assert.Equal(HttpStatusCode.OK, revDay11.StatusCode);
            var body = await revDay11.Content.ReadFromJsonAsync<ReviewResultDto>(TestWebApiHost.JsonOptions);
            Assert.Equal(2, body!.Streak!.CurrentStreak);
            Assert.True(body.Streak.StreakIncreasedNow);
        }

        // 5. Bỏ lỡ ngày 12/12 -> Ngày 13/12 kiểm tra GET /api/v1/streak tiêu thụ 1 StreakFreeze (3 -> 2), giữ streak = 2, sau đó ôn n5K2 (Nhớ) nâng streak lên 3
        clock.CurrentUtcNow = new DateTimeOffset(2026, 12, 13, 8, 0, 0, TimeSpan.Zero);
        using (var streakDay13 = await host.Client.SendAsync(TestWebApiHost.WithBearer(HttpMethod.Get, "/api/v1/streak", token)))
        {
            Assert.Equal(HttpStatusCode.OK, streakDay13.StatusCode);
            var s = await streakDay13.Content.ReadFromJsonAsync<StreakStatusDto>(TestWebApiHost.JsonOptions);
            Assert.Equal(2, s!.CurrentStreak);
            Assert.Equal(2, s.StreakFreezeCount);
            Assert.False(s.StreakIncreasedNow);
        }

        using (var revDay13 = await host.Client.SendAsync(TestWebApiHost.WithBearer(
                   HttpMethod.Post,
                   "/api/v1/reviews",
                   token,
                   JsonContent.Create(new ReviewRequest(Guid.NewGuid(), n5K2, ReviewQuality.ButtonGood, 900)))))
        {
            Assert.Equal(HttpStatusCode.OK, revDay13.StatusCode);
            var body = await revDay13.Content.ReadFromJsonAsync<ReviewResultDto>(TestWebApiHost.JsonOptions);
            Assert.Equal(3, body!.Streak!.CurrentStreak);
            Assert.Equal(2, body.Streak.StreakFreezeCount);
            Assert.True(body.Streak.StreakIncreasedNow);
        }

        // 6. Bỏ lỡ 2 ngày 14/12 và 15/12 (tiêu thụ nốt 2 StreakFreeze còn lại -> 0) -> Ngày 16/12 chưa gãy chuỗi, ôn tiếp n5K2 (Nhớ) nâng streak lên 4!
        clock.CurrentUtcNow = new DateTimeOffset(2026, 12, 16, 8, 0, 0, TimeSpan.Zero);
        using (var revDay16 = await host.Client.SendAsync(TestWebApiHost.WithBearer(
                   HttpMethod.Post,
                   "/api/v1/reviews",
                   token,
                   JsonContent.Create(new ReviewRequest(Guid.NewGuid(), n5K2, ReviewQuality.ButtonGood, 820)))))
        {
            Assert.Equal(HttpStatusCode.OK, revDay16.StatusCode);
            var body = await revDay16.Content.ReadFromJsonAsync<ReviewResultDto>(TestWebApiHost.JsonOptions);
            Assert.Equal(4, body!.Streak!.CurrentStreak);
            Assert.Equal(4, body.Streak.LongestStreak);
            Assert.Equal(0, body.Streak.StreakFreezeCount);
        }

        // 7. Bỏ lỡ ngày 17/12 và 18/12 khi StreakFreezeCount = 0 -> chuỗi gãy về 0, LongestStreak giữ 4.
        // Ngày 19/12: học viên ôn trễ n5K1 (Nhớ -> đạt Mastered!) và ôn n4K1 (Quên) => khởi động chuỗi mới CurrentStreak = 1, LongestStreak = 4.
        clock.CurrentUtcNow = new DateTimeOffset(2026, 12, 19, 9, 0, 0, TimeSpan.Zero);
        using (var revDay19First = await host.Client.SendAsync(TestWebApiHost.WithBearer(
                   HttpMethod.Post,
                   "/api/v1/reviews",
                   token,
                   JsonContent.Create(new ReviewRequest(Guid.NewGuid(), n5K1, ReviewQuality.ButtonGood, 840)))))
        {
            Assert.Equal(HttpStatusCode.OK, revDay19First.StatusCode);
            var body = await revDay19First.Content.ReadFromJsonAsync<ReviewResultDto>(TestWebApiHost.JsonOptions);
            Assert.Equal(KanjiProgressState.Mastered, body!.State);
            Assert.Equal(1, body.Streak!.CurrentStreak);
            Assert.Equal(4, body.Streak.LongestStreak);
            Assert.True(body.Streak.StreakIncreasedNow);
        }

        using (var revDay19Second = await host.Client.SendAsync(TestWebApiHost.WithBearer(
                   HttpMethod.Post,
                   "/api/v1/reviews",
                   token,
                   JsonContent.Create(new ReviewRequest(Guid.NewGuid(), n4K1, ReviewQuality.ButtonForgot, 1500)))))
        {
            Assert.Equal(HttpStatusCode.OK, revDay19Second.StatusCode);
            var body = await revDay19Second.Content.ReadFromJsonAsync<ReviewResultDto>(TestWebApiHost.JsonOptions);
            Assert.Equal(1, body!.Streak!.CurrentStreak);
            Assert.False(body.Streak.StreakIncreasedNow); // Lượt thứ 2 trong ngày không tăng thêm streak
        }

        // 8. Kiểm chứng JSON chuẩn OpenAPI trên GET /api/v1/stats/summary và GET /api/v1/streak vào ngày 19/12:
        // - Cửa sổ 7 ngày [13/12 .. 19/12] có 4 lượt ôn: 13/12 (Nhớ), 16/12 (Nhớ), 19/12 (Nhớ + Quên) => recallRate7d = 3 / 4 = 0.75
        // - Toàn thời gian có 6 lượt ôn (thêm 10/12 Nhớ & 11/12 Dễ) => recallRateAllTime = 5 / 6 = 0.8333
        // - reviewsToday = 2, learnedCount = 3 (2 chữ N5 + 1 chữ N4), masteredCount = 1 (n5K1)
        using var finalStatsResp = await host.Client.SendAsync(TestWebApiHost.WithBearer(HttpMethod.Get, "/api/v1/stats/summary", token));
        Assert.Equal(HttpStatusCode.OK, finalStatsResp.StatusCode);
        var rawStatsJson = await finalStatsResp.Content.ReadAsStringAsync();

        using (var doc = JsonDocument.Parse(rawStatsJson))
        {
            var root = doc.RootElement;
            Assert.Equal(0.75, root.GetProperty("recallRate7d").GetDouble());
            Assert.Equal(0.8333, root.GetProperty("recallRateAllTime").GetDouble());
            Assert.Equal(4, root.GetProperty("totalReviews7d").GetInt32());
            Assert.Equal(3, root.GetProperty("learnedCount").GetInt32());
            Assert.Equal(1, root.GetProperty("masteredCount").GetInt32());
            Assert.Equal(2, root.GetProperty("reviewsToday").GetInt32());

            var streakNode = root.GetProperty("streak");
            Assert.Equal(1, streakNode.GetProperty("currentStreak").GetInt32());
            Assert.Equal(4, streakNode.GetProperty("longestStreak").GetInt32());
            Assert.Equal(0, streakNode.GetProperty("streakFreezeCount").GetInt32());
            Assert.Equal("2026-12-19", streakNode.GetProperty("lastStudyDate").GetString());

            var byLevel = root.GetProperty("byLevel");
            Assert.Equal(5, byLevel.GetArrayLength());
            Assert.Equal(5, byLevel[0].GetProperty("level").GetInt32());
            Assert.Equal(2, byLevel[0].GetProperty("learned").GetInt32());
            Assert.Equal(1, byLevel[0].GetProperty("mastered").GetInt32());
            Assert.Equal(3, byLevel[0].GetProperty("total").GetInt32());

            Assert.Equal(4, byLevel[1].GetProperty("level").GetInt32());
            Assert.Equal(1, byLevel[1].GetProperty("learned").GetInt32());
            Assert.Equal(0, byLevel[1].GetProperty("mastered").GetInt32());
            Assert.Equal(2, byLevel[1].GetProperty("total").GetInt32());
        }

        // 9. Unit test trực tiếp các nhánh phản hồi của StatsController & StreakController
        var fakeStatsSvc = new FakeStatsService();
        var statsController = new StatsController(fakeStatsSvc);
        Assert.IsType<OkObjectResult>((await statsController.GetStatsSummary(CancellationToken.None)).Result);

        fakeStatsSvc.NextResult = new(default, StatsError.Unauthorized, "unauth");
        var statsUnauth = Assert.IsType<ObjectResult>((await statsController.GetStatsSummary(CancellationToken.None)).Result);
        Assert.Equal(StatusCodes.Status401Unauthorized, statsUnauth.StatusCode);

        fakeStatsSvc.NextResult = new(default, StatsError.InvalidInput, "bad");
        var statsBad = Assert.IsType<ObjectResult>((await statsController.GetStatsSummary(CancellationToken.None)).Result);
        Assert.Equal(StatusCodes.Status400BadRequest, statsBad.StatusCode);

        var fakeStreakSvc = new FakeStreakService();
        var streakController = new StreakController(fakeStreakSvc);
        Assert.IsType<OkObjectResult>((await streakController.GetStreak(CancellationToken.None)).Result);

        fakeStreakSvc.NextResult = new(default, StatsError.Unauthorized, "unauth");
        var streakUnauth = Assert.IsType<ObjectResult>((await streakController.GetStreak(CancellationToken.None)).Result);
        Assert.Equal(StatusCodes.Status401Unauthorized, streakUnauth.StatusCode);

        fakeStreakSvc.NextResult = new(default, StatsError.InvalidInput, "bad");
        var streakBad = Assert.IsType<ObjectResult>((await streakController.GetStreak(CancellationToken.None)).Result);
        Assert.Equal(StatusCodes.Status400BadRequest, streakBad.StatusCode);
    }
}
