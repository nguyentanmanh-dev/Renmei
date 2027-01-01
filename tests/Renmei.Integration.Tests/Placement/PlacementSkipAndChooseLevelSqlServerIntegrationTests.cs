using System.Net;
using System.Net.Http.Json;
using System.Text;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Renmei.Application.Features.Auth;
using Renmei.Application.Features.Learning;
using Renmei.Application.Features.Placement;
using Renmei.Application.Features.Profile;
using Renmei.Domain.Learning;
using Renmei.Domain.Placement;
using Renmei.Infrastructure.Persistence;
using Renmei.Integration.Tests.Infrastructure;

namespace Renmei.Integration.Tests.PlacementOnboarding;

[Collection(SqlServerIntegrationCollection.CollectionName)]
public sealed class PlacementSkipAndChooseLevelSqlServerIntegrationTests(SqlServerDatabaseFixture fixture)
{
    private const string StrongPassword = "RenmeiPlacement#2027!";

    // 2026-12-31 18:30:00 UTC == 2027-01-01 01:30:00 tại múi giờ Asia/Ho_Chi_Minh (UTC+7)
    private static readonly DateTimeOffset VietnamNewYearUtc = new(2026, 12, 31, 18, 30, 0, TimeSpan.Zero);

    private async Task<Dictionary<int, IReadOnlyList<int>>> SeedPublishedKanjiAcrossAllJlptLevelsAsync()
    {
        var ids = await fixture.Factory.SeedPublishedKanjiBatchAsync(
            ("日", 5, "NHẬT", "ニチ"),
            ("月", 5, "NGUYỆT", "ゲツ"),
            ("火", 5, "HỎA", "カ"),
            ("経", 4, "KINH", "ケイ"),
            ("験", 4, "NGHIỆM", "ケン"),
            ("特", 4, "ĐẶC", "トク"),
            ("影", 3, "ẢNH", "エイ"),
            ("響", 3, "HƯỞNG", "キョウ"),
            ("確", 3, "XÁC", "カク"),
            ("妥", 2, "THỎA", "ダ"),
            ("協", 2, "HIỆP", "キョウ"),
            ("矛", 2, "MÂU", "ム"),
            ("曖", 1, "ÁI", "アイ"),
            ("昧", 1, "MUỘI", "マイ"),
            ("網", 1, "VÕNG", "モウ"));

        return new Dictionary<int, IReadOnlyList<int>>
        {
            [5] = [ids[0], ids[1], ids[2]],
            [4] = [ids[3], ids[4], ids[5]],
            [3] = [ids[6], ids[7], ids[8]],
            [2] = [ids[9], ids[10], ids[11]],
            [1] = [ids[12], ids[13], ids[14]]
        };
    }

    [Fact]
    [Trait("Category", "SqlServerIntegration")]
    [Trait("Requirement", "FR-002")]
    [Trait("Requirement", "NFR-005")]
    public async Task SkipPlacement_sets_default_N5_abandons_open_attempt_initializes_N5_DailyQueue_in_user_timezone_and_locks_higher_levels_on_SqlServer()
    {
        await fixture.ResetDatabaseStateAsync(VietnamNewYearUtc);
        var byLevel = await SeedPublishedKanjiAcrossAllJlptLevelsAsync();

        using var publicClient = fixture.Factory.CreateClient();
        var auth = await fixture.Factory.RegisterAndLoginAsync(
            publicClient,
            "skip.n5.vn@renmei.vn",
            StrongPassword,
            displayName: "Học Viên Bỏ Qua N5",
            timeZone: "Asia/Ho_Chi_Minh");

        Assert.Null(auth.User.CurrentLevel);

        using var client = fixture.Factory.CreateBearerClient(auth.AccessToken);

        // 1. Học viên mở thử màn hình bài test (tạo 1 PlacementAttempt InProgress) rồi quyết định bấm "Bỏ qua / Bắt đầu từ đầu"
        using var startResp = await client.PostAsync("/api/v1/placement-test/attempts", content: null);
        Assert.Equal(HttpStatusCode.Created, startResp.StatusCode);
        var startedAttempt = await startResp.Content.ReadFromJsonAsync<PlacementAttemptDto>(RenmeiWebApplicationFactory.JsonOptions);
        Assert.NotNull(startedAttempt);

        // 2. Gọi POST /api/v1/placement-test/skip -> đặt CurrentLevel = 5 (N5) và khởi tạo ngay hàng đợi học N5 (FR-002 AC-02)
        using var skipResp = await client.PostAsync("/api/v1/placement-test/skip", content: null);
        Assert.Equal(HttpStatusCode.OK, skipResp.StatusCode);

        var profile = await skipResp.Content.ReadFromJsonAsync<UserProfileDto>(RenmeiWebApplicationFactory.JsonOptions);
        Assert.NotNull(profile);
        Assert.Equal(5, profile.CurrentLevel);

        // 3. Kiểm tra trực tiếp trong SQL Server: Users.CurrentLevel = 5, PlacementAttempt đã chuyển sang Abandoned,
        // và bảng DailyQueues đã được khởi tạo theo đúng ngày địa phương 2027-01-01 (Asia/Ho_Chi_Minh) chứ không bị lệch về 2026-12-31 UTC
        var expectedLocalStudyDate = new DateOnly(2027, 1, 1);
        using (var scope = fixture.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

            var dbUser = await db.Users.AsNoTracking().SingleAsync(u => u.Id == auth.User.Id);
            Assert.Equal(5, dbUser.CurrentLevel);

            var dbAttempt = await db.PlacementAttempts.AsNoTracking().SingleAsync(a => a.Id == startedAttempt.AttemptId);
            Assert.Equal(PlacementAttemptStatus.Abandoned, dbAttempt.Status);
            Assert.Equal(VietnamNewYearUtc.UtcDateTime, dbAttempt.CompletedAt);

            var dbQueue = await db.DailyQueues.AsNoTracking().SingleAsync(q => q.UserId == auth.User.Id);
            Assert.Equal(expectedLocalStudyDate, dbQueue.Date);
            Assert.Equal(3, dbQueue.NewCardsCount);
            Assert.Equal(0, dbQueue.ReviewCardsCount);
        }

        // 4. GET /api/v1/queue/today trả đúng 3 chữ N5 của ngày 2027-01-01; POST /api/v1/learning/start khóa chặt N4..N1 (403 kanji-level-locked)
        var todayQueue = await client.GetFromJsonAsync<DailyQueueDto>("/api/v1/queue/today", RenmeiWebApplicationFactory.JsonOptions);
        Assert.NotNull(todayQueue);
        Assert.Equal(expectedLocalStudyDate, todayQueue.Date);
        Assert.Equal(3, todayQueue.NewCardsCount);
        Assert.All(todayQueue.Items, item =>
        {
            Assert.Equal(QueueItemKind.New, item.Kind);
            Assert.Equal(5, item.Kanji.JlptLevel);
            Assert.Equal(expectedLocalStudyDate, item.DueDate);
        });

        foreach (var lockedLevel in new[] { 4, 3, 2, 1 })
        {
            using var lockedResp = await client.PostAsJsonAsync(
                "/api/v1/learning/start",
                new StartLearningRequest([byLevel[lockedLevel][0]]));
            Assert.Equal(HttpStatusCode.Forbidden, lockedResp.StatusCode);
            var problem = await lockedResp.Content.ReadFromJsonAsync<ProblemDetails>(RenmeiWebApplicationFactory.JsonOptions);
            Assert.Equal("kanji-level-locked", problem!.Type);
        }

        // Nộp lại attempt đã bị đóng khi Skip -> 409 placement-attempt-not-in-progress
        using var staleSubmit = await client.PostAsJsonAsync(
            $"/api/v1/placement-test/attempts/{startedAttempt.AttemptId}/submit",
            new PlacementSubmitRequest([]));
        Assert.Equal(HttpStatusCode.Conflict, staleSubmit.StatusCode);
    }

    [Fact]
    [Trait("Category", "SqlServerIntegration")]
    [Trait("Requirement", "FR-002")]
    [Trait("Requirement", "NFR-005")]
    public async Task SelfSelect_level_I_Know_My_Level_unlocks_N5_through_chosen_level_without_requiring_placement_attempt_on_SqlServer()
    {
        await fixture.ResetDatabaseStateAsync(VietnamNewYearUtc);
        var byLevel = await SeedPublishedKanjiAcrossAllJlptLevelsAsync();

        using var publicClient = fixture.Factory.CreateClient();
        var auth = await fixture.Factory.RegisterAndLoginAsync(
            publicClient,
            "self.level.n3@renmei.vn",
            StrongPassword,
            displayName: "Tôi Đã Biết Trình Độ",
            timeZone: "Asia/Ho_Chi_Minh");

        using var client = fixture.Factory.CreateBearerClient(auth.AccessToken);

        // Đặt mục tiêu ngày = 3 thẻ để kiểm tra hàng đợi ưu tiên nạp đúng 3 thẻ N3 đầu tiên
        Assert.Equal(
            HttpStatusCode.OK,
            (await client.PatchAsJsonAsync("/api/v1/me", new UpdateProfileRequest(DailyNewCardGoal: 3))).StatusCode);

        // 1. Kiểm tra từ chối các payload không hợp lệ trên PUT /api/v1/me/level trước khi chọn level thật
        using (var missingLevelResp = await client.PutAsync(
                   "/api/v1/me/level",
                   new StringContent("{}", Encoding.UTF8, "application/json")))
        {
            Assert.Equal(HttpStatusCode.BadRequest, missingLevelResp.StatusCode);
        }

        foreach (var invalidLevel in new[] { 0, -2, 6 })
        {
            using var badResp = await client.PutAsJsonAsync("/api/v1/me/level", new ChooseLevelRequest(invalidLevel));
            Assert.Equal(HttpStatusCode.BadRequest, badResp.StatusCode);
            var problem = await badResp.Content.ReadFromJsonAsync<ProblemDetails>(RenmeiWebApplicationFactory.JsonOptions);
            Assert.Equal("validation-error", problem!.Type);
        }

        // 2. Học viên chọn thẳng "Tôi đã biết trình độ của mình" -> N3 (level = 3) mà KHÔNG hề tạo bất kỳ PlacementAttempt nào (FR-002 AC-03, NFR-005.1)
        using var chooseResp = await client.PutAsJsonAsync("/api/v1/me/level", new ChooseLevelRequest(3));
        Assert.Equal(HttpStatusCode.OK, chooseResp.StatusCode);

        var updatedProfile = await chooseResp.Content.ReadFromJsonAsync<UserProfileDto>(RenmeiWebApplicationFactory.JsonOptions);
        Assert.NotNull(updatedProfile);
        Assert.Equal(3, updatedProfile.CurrentLevel);

        using (var scope = fixture.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            Assert.Equal(0, await db.PlacementAttempts.CountAsync(a => a.UserId == auth.User.Id));
            var dbUser = await db.Users.AsNoTracking().SingleAsync(u => u.Id == auth.User.Id);
            Assert.Equal(3, dbUser.CurrentLevel);
        }

        // 3. Hàng đợi hôm nay tự động nạp 3 thẻ mới đúng cấp N3 đã chọn
        var n3Queue = await client.GetFromJsonAsync<DailyQueueDto>("/api/v1/queue/today", RenmeiWebApplicationFactory.JsonOptions);
        Assert.NotNull(n3Queue);
        Assert.Equal(3, n3Queue.NewCardsCount);
        Assert.All(n3Queue.Items, item => Assert.Equal(3, item.Kanji.JlptLevel));

        // Nâng hạn mức mục tiêu ngày lên 10 để kiểm tra mở khóa chủ động qua POST /api/v1/learning/start:
        // các chữ N5, N4, N3 đều được mở khóa (200 OK), trong khi N2 và N1 bị chặn (403 kanji-level-locked)
        Assert.Equal(
            HttpStatusCode.OK,
            (await client.PatchAsJsonAsync("/api/v1/me", new UpdateProfileRequest(DailyNewCardGoal: 10))).StatusCode);

        foreach (var unlockedLevel in new[] { 5, 4, 3 })
        {
            using var unlockResp = await client.PostAsJsonAsync(
                "/api/v1/learning/start",
                new StartLearningRequest([byLevel[unlockedLevel][0]]));
            Assert.Equal(HttpStatusCode.OK, unlockResp.StatusCode);
        }

        foreach (var lockedLevel in new[] { 2, 1 })
        {
            using var lockedResp = await client.PostAsJsonAsync(
                "/api/v1/learning/start",
                new StartLearningRequest([byLevel[lockedLevel][0]]));
            Assert.Equal(HttpStatusCode.Forbidden, lockedResp.StatusCode);
            var problem = await lockedResp.Content.ReadFromJsonAsync<ProblemDetails>(RenmeiWebApplicationFactory.JsonOptions);
            Assert.Equal("kanji-level-locked", problem!.Type);
        }
    }

    [Fact]
    [Trait("Category", "SqlServerIntegration")]
    [Trait("Requirement", "FR-002")]
    [Trait("Requirement", "FR-003")]
    [Trait("Requirement", "NFR-005")]
    public async Task Switching_between_chosen_levels_and_Skip_to_N5_replaces_untouched_cards_while_preserving_reviewed_SRS_history_on_SqlServer()
    {
        await fixture.ResetDatabaseStateAsync(VietnamNewYearUtc);
        var byLevel = await SeedPublishedKanjiAcrossAllJlptLevelsAsync();

        using var publicClient = fixture.Factory.CreateClient();
        var auth = await fixture.Factory.RegisterAndLoginAsync(
            publicClient,
            "switch.level@renmei.vn",
            StrongPassword,
            displayName: "Học Viên Đổi Level",
            timeZone: "UTC");

        using var client = fixture.Factory.CreateBearerClient(auth.AccessToken);
        Assert.Equal(
            HttpStatusCode.OK,
            (await client.PatchAsJsonAsync("/api/v1/me", new UpdateProfileRequest(DailyNewCardGoal: 3))).StatusCode);

        // 1. Học viên chọn N2 (level = 2) -> hàng đợi mở khóa 3 thẻ N2
        Assert.Equal(
            HttpStatusCode.OK,
            (await client.PutAsJsonAsync("/api/v1/me/level", new ChooseLevelRequest(2))).StatusCode);

        var n2Queue = await client.GetFromJsonAsync<DailyQueueDto>("/api/v1/queue/today", RenmeiWebApplicationFactory.JsonOptions);
        Assert.NotNull(n2Queue);
        Assert.Equal([2, 2, 2], n2Queue.Items.Select(i => i.Kanji.JlptLevel));

        // 2. Học viên ôn tập thật 1 thẻ N2 đầu tiên (chấm Nhớ = 4 -> hẹn ngày mai, ghi 1 dòng ReviewLogs),
        // để lại 2 thẻ N2 chưa từng ôn tập (untouched)
        var studiedN2Id = byLevel[2][0];
        using var reviewResp = await client.PostAsJsonAsync(
            "/api/v1/reviews",
            new ReviewRequest(Guid.NewGuid(), studiedN2Id, ReviewQuality.ButtonGood, TimeTakenMs: 1100));
        Assert.Equal(HttpStatusCode.OK, reviewResp.StatusCode);

        // 3. Học viên thấy N2 khó nên bấm "Bỏ qua / Bắt đầu từ đầu" (POST /api/v1/placement-test/skip -> N5 = 5):
        // - 2 thẻ N2 chưa ôn bị thu hồi khỏi UserKanjiProgress và thay bằng 2 thẻ N5 mới (vì hôm nay đã học 1 thẻ mới trên quota 3)
        // - Thẻ N2 đã ôn thật vẫn giữ nguyên tiến độ SM-2 và ReviewLogs trong SQL Server!
        using var skipResp = await client.PostAsync("/api/v1/placement-test/skip", content: null);
        Assert.Equal(HttpStatusCode.OK, skipResp.StatusCode);

        var queueAfterSkip = await client.GetFromJsonAsync<DailyQueueDto>("/api/v1/queue/today", RenmeiWebApplicationFactory.JsonOptions);
        Assert.NotNull(queueAfterSkip);
        Assert.Equal(1, queueAfterSkip.CompletedToday);
        Assert.Equal(2, queueAfterSkip.NewCardsCount);
        Assert.Equal([5, 5], queueAfterSkip.Items.Select(i => i.Kanji.JlptLevel));

        // 4. Học viên tiếp tục chuyển sang "Tôi đã biết trình độ" -> N4 (PUT /api/v1/me/level { level: 4 }):
        // - 2 thẻ N5 chưa ôn lập tức được thay bằng 2 thẻ N4
        // - Thẻ N2 đã ôn vẫn được bảo toàn nguyên vẹn trong SQL Server
        using var chooseN4Resp = await client.PutAsJsonAsync("/api/v1/me/level", new ChooseLevelRequest(4));
        Assert.Equal(HttpStatusCode.OK, chooseN4Resp.StatusCode);

        var queueAfterN4 = await client.GetFromJsonAsync<DailyQueueDto>("/api/v1/queue/today", RenmeiWebApplicationFactory.JsonOptions);
        Assert.NotNull(queueAfterN4);
        Assert.Equal(2, queueAfterN4.NewCardsCount);
        Assert.Equal([4, 4], queueAfterN4.Items.Select(i => i.Kanji.JlptLevel));

        using var verifyScope = fixture.Factory.Services.CreateScope();
        var verifyDb = verifyScope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        var preservedN2 = await verifyDb.UserKanjiProgress
            .AsNoTracking()
            .SingleOrDefaultAsync(p => p.UserId == auth.User.Id && p.KanjiId == studiedN2Id);
        Assert.NotNull(preservedN2);
        Assert.Equal(1, preservedN2.Repetitions);
        Assert.Equal(1, preservedN2.IntervalDays);
        Assert.Equal(1, await verifyDb.ReviewLogs.CountAsync(r => r.UserId == auth.User.Id && r.KanjiId == studiedN2Id));

        var untouchedN2Remaining = await verifyDb.UserKanjiProgress
            .AsNoTracking()
            .CountAsync(p => p.UserId == auth.User.Id && (p.KanjiId == byLevel[2][1] || p.KanjiId == byLevel[2][2]));
        Assert.Equal(0, untouchedN2Remaining);
    }
}
