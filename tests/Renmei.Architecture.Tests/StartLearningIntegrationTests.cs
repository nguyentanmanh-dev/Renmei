using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Renmei.Application.Features.Kanji;
using Renmei.Application.Features.Learning;
using Renmei.Architecture.Tests.Support;
using Renmei.Domain.Content;
using Renmei.Domain.Enums;
using Renmei.Domain.Learning;
using Renmei.Domain.Users;
using Renmei.Infrastructure.Persistence;
using Renmei.WebApi.Controllers;
using Serilog.Core;
using Serilog.Events;
using Serilog.Formatting.Compact;

namespace Renmei.Architecture.Tests;

public sealed class StartLearningIntegrationTests
{
    private sealed class MutableTimeProvider(DateTimeOffset initialUtcNow) : TimeProvider
    {
        public DateTimeOffset CurrentUtcNow { get; set; } = initialUtcNow;
        public override DateTimeOffset GetUtcNow() => CurrentUtcNow;
    }

    private sealed class InMemoryLogSink : ILogEventSink
    {
        private readonly ConcurrentQueue<LogEvent> _events = new();
        public IReadOnlyList<LogEvent> Events => _events.ToArray();
        public void Emit(LogEvent logEvent) => _events.Enqueue(logEvent);
    }

    private sealed class FakeDailyQueueService : IDailyQueueService
    {
        public LearningResult<DailyQueueDto> NextResult { get; set; } =
            new(new DailyQueueDto(new DateOnly(2026, 12, 12), 0, 0, 10, 0, []));

        public Task<LearningResult<DailyQueueDto>> StartLearningNewKanjiAsync(StartLearningRequest request, CancellationToken ct = default)
            => Task.FromResult(NextResult);

        public Task<LearningResult<DailyQueueDto>> GetTodayQueueAsync(CancellationToken ct = default)
            => Task.FromResult(NextResult);
    }

    private static async Task<int> SeedKanjiWithMediaAsync(
        TestWebApiHost host,
        string character,
        int level,
        KanjiStatus status = KanjiStatus.Published,
        string hanViet = "nhật")
    {
        using var scope = host.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        var kanji = new Kanji(character, level, 1, null, new DateTime(2026, 11, 1, 0, 0, 0, DateTimeKind.Utc));
        kanji.UpdateContent(
            jlptLevel: level,
            strokeCount: 4,
            radical: character,
            mnemonicVi: $"Gợi nhớ {hanViet}",
            imageUrl: $"/media/n{level}/image/{character}.webp",
            animationUrl: $"/media/n{level}/stroke/{character}.mp4",
            audioUrl: $"/media/n{level}/audio/{character}.mp3",
            sourceId: 1,
            by: null,
            nowUtc: new DateTime(2026, 11, 1, 0, 0, 0, DateTimeKind.Utc));
        kanji.ReplaceReadings([new KanjiReading(0, ReadingType.On, "ニチ", "nichi", isPrimary: true, sortOrder: 0)]);
        kanji.ReplaceMeanings([new KanjiMeaning(0, MeaningType.HanViet, hanViet, isPrimary: true, sortOrder: 0)]);
        kanji.ReplaceExampleWords([new ExampleWord(0, $"{character}本", "にほん", "Nhật Bản", 1, level, null, 0, "日本へ行きます。")]);
        typeof(Kanji).GetProperty(nameof(Kanji.Status))!.SetValue(kanji, status);

        db.Kanji.Add(kanji);
        await db.SaveChangesAsync();
        return kanji.Id;
    }

    private static async Task ConfigureLearnerLevelAndGoalAsync(
        TestWebApiHost host,
        Guid userId,
        int? currentLevel,
        int dailyNewCardGoal)
    {
        using var scope = host.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var user = await db.Users.SingleAsync(u => u.Id == userId);

        if (currentLevel.HasValue)
        {
            user.SetCurrentLevel(currentLevel.Value);
        }

        typeof(User).GetProperty(nameof(User.DailyNewCardGoal))!.SetValue(user, dailyNewCardGoal);
        await db.SaveChangesAsync();
    }

    /// <summary>
    /// Kiểm thử toàn luồng HTTP POST /api/v1/learning/start:
    /// - Học viên N5 chỉ mở khóa chữ N5 (trả 403 kanji-level-locked khi xin mở chữ N3/N2).
    /// - Học viên N3 tự động mở khóa chữ N3 kèm đầy đủ KanjiDetail (media, readings, meanings, exampleWords),
    ///   đồng bộ trạng thái Learning sang GET /api/v1/kanji/{id} và kết hợp mượt với POST /api/v1/reviews.
    /// </summary>
    [Fact]
    [Trait("Requirement", "FR-004")]
    [Trait("Requirement", "FR-005")]
    public async Task PostLearningStart_unlocks_kanji_matching_user_level_blocks_higher_JLPT_levels_and_integrates_with_PostReviews()
    {
        var clock = new MutableTimeProvider(new DateTimeOffset(2026, 12, 12, 10, 0, 0, TimeSpan.Zero));
        await using var host = await TestWebApiHost.StartAsync(clock: clock);

        const string password = "StrongPassword#2026";
        var n5Learner = await host.SeedUserWithTimeZoneAsync("n5-api@renmei.vn", password, "Asia/Ho_Chi_Minh", RoleIds.User);
        var n3Learner = await host.SeedUserWithTimeZoneAsync("n3-api@renmei.vn", password, "Asia/Ho_Chi_Minh", RoleIds.User);

        await ConfigureLearnerLevelAndGoalAsync(host, n5Learner.Id, currentLevel: null, dailyNewCardGoal: 2);
        await ConfigureLearnerLevelAndGoalAsync(host, n3Learner.Id, currentLevel: 3, dailyNewCardGoal: 2);

        var n5Id1 = await SeedKanjiWithMediaAsync(host, "日", level: 5, hanViet: "nhật");
        var n5Id2 = await SeedKanjiWithMediaAsync(host, "月", level: 5, hanViet: "nguyệt");
        var n5Id3 = await SeedKanjiWithMediaAsync(host, "火", level: 5, hanViet: "hỏa");
        var n3Id1 = await SeedKanjiWithMediaAsync(host, "政", level: 3, hanViet: "chính");
        var n3Id2 = await SeedKanjiWithMediaAsync(host, "経", level: 3, hanViet: "kinh");
        var n2LockedId = await SeedKanjiWithMediaAsync(host, "憲", level: 2, hanViet: "hiến");

        var nowWallUtc = DateTime.UtcNow;
        var n5Token = host.CreateCustomAccessToken(n5Learner.Id, nowWallUtc.AddMinutes(-1), nowWallUtc.AddHours(1), RoleNames.User);
        var n3Token = host.CreateCustomAccessToken(n3Learner.Id, nowWallUtc.AddMinutes(-1), nowWallUtc.AddHours(1), RoleNames.User);

        // 1. Học viên N5 (CurrentLevel = null -> N5) xin mở chữ N3 -> 403 Forbidden (kanji-level-locked)
        var lockedForN5Resp = await host.Client.SendAsync(TestWebApiHost.WithBearer(
            HttpMethod.Post,
            "/api/v1/learning/start",
            n5Token,
            JsonContent.Create(new StartLearningRequest([n3Id1]))));
        Assert.Equal(HttpStatusCode.Forbidden, lockedForN5Resp.StatusCode);
        Assert.Equal("application/problem+json", lockedForN5Resp.Content.Headers.ContentType?.MediaType);
        var lockedProblem = await lockedForN5Resp.Content.ReadFromJsonAsync<ProblemDetails>(TestWebApiHost.JsonOptions);
        Assert.Equal("kanji-level-locked", lockedProblem!.Type);

        // 2. Học viên N5 gửi body "{}" tự động mở khóa đúng 2 chữ N5 theo DailyNewCardGoal = 2
        var n5StartResp = await host.Client.SendAsync(TestWebApiHost.WithBearer(
            HttpMethod.Post,
            "/api/v1/learning/start",
            n5Token,
            new StringContent("{}", Encoding.UTF8, "application/json")));
        Assert.Equal(HttpStatusCode.OK, n5StartResp.StatusCode);

        var rawJson = await n5StartResp.Content.ReadAsStringAsync();
        using (var doc = JsonDocument.Parse(rawJson))
        {
            var root = doc.RootElement;
            Assert.Equal("2026-12-12", root.GetProperty("date").GetString());
            Assert.Equal(2, root.GetProperty("newCardsCount").GetInt32());
            Assert.Equal(0, root.GetProperty("reviewCardsCount").GetInt32());
            Assert.Equal(2, root.GetProperty("dailyGoal").GetInt32());
            Assert.Equal(0, root.GetProperty("completedToday").GetInt32());

            var firstItem = root.GetProperty("items")[0];
            Assert.Equal(n5Id1, firstItem.GetProperty("kanjiId").GetInt32());
            Assert.Equal("New", firstItem.GetProperty("kind").GetString());
            Assert.Equal("2026-12-12", firstItem.GetProperty("dueDate").GetString());

            var kanjiObj = firstItem.GetProperty("kanji");
            Assert.Equal("Learning", kanjiObj.GetProperty("state").GetString());
            Assert.False(string.IsNullOrWhiteSpace(kanjiObj.GetProperty("mnemonicImageUrl").GetString()));
            Assert.False(string.IsNullOrWhiteSpace(kanjiObj.GetProperty("strokeOrderAnimationUrl").GetString()));
            Assert.Equal(1, kanjiObj.GetProperty("readings").GetArrayLength());
            Assert.Equal(1, kanjiObj.GetProperty("meanings").GetArrayLength());
            Assert.Equal(1, kanjiObj.GetProperty("exampleWords").GetArrayLength());
        }

        // Xin mở thêm chữ N5 thứ 3 vượt DailyNewCardGoal = 2 -> 400 daily-new-goal-exceeded
        var overGoalResp = await host.Client.SendAsync(TestWebApiHost.WithBearer(
            HttpMethod.Post,
            "/api/v1/learning/start",
            n5Token,
            JsonContent.Create(new StartLearningRequest([n5Id3]))));
        Assert.Equal(HttpStatusCode.BadRequest, overGoalResp.StatusCode);
        var overGoalProblem = await overGoalResp.Content.ReadFromJsonAsync<ProblemDetails>(TestWebApiHost.JsonOptions);
        Assert.Equal("daily-new-goal-exceeded", overGoalProblem!.Type);

        // 3. Học viên N3 (CurrentLevel = 3): chặn mở chữ N2 (403), tự động mở đúng 2 chữ N3 và ghép nối mượt với POST /api/v1/reviews
        var lockedForN3Resp = await host.Client.SendAsync(TestWebApiHost.WithBearer(
            HttpMethod.Post,
            "/api/v1/learning/start",
            n3Token,
            JsonContent.Create(new StartLearningRequest([n2LockedId]))));
        Assert.Equal(HttpStatusCode.Forbidden, lockedForN3Resp.StatusCode);

        var n3StartResp = await host.Client.SendAsync(TestWebApiHost.WithBearer(
            HttpMethod.Post,
            "/api/v1/learning/start",
            n3Token,
            JsonContent.Create(new StartLearningRequest())));
        Assert.Equal(HttpStatusCode.OK, n3StartResp.StatusCode);
        var n3Queue = await n3StartResp.Content.ReadFromJsonAsync<DailyQueueDto>(TestWebApiHost.JsonOptions);
        Assert.Equal([n3Id1, n3Id2], n3Queue!.Items.Select(i => i.KanjiId));

        // GET /api/v1/kanji/{n3Id1} phản ánh ngay State = Learning
        var detailResp = await host.Client.SendAsync(TestWebApiHost.WithBearer(HttpMethod.Get, $"/api/v1/kanji/{n3Id1}", n3Token));
        var detail = await detailResp.Content.ReadFromJsonAsync<KanjiDetailDto>(TestWebApiHost.JsonOptions);
        Assert.Equal(KanjiProgressState.Learning, detail!.State);

        // Chấm Nhớ (4) cho n3Id1 qua POST /api/v1/reviews -> gọi lại POST /api/v1/learning/start thấy còn 1 thẻ mới và completedToday = 1
        var reviewResp = await host.Client.SendAsync(TestWebApiHost.WithBearer(
            HttpMethod.Post,
            "/api/v1/reviews",
            n3Token,
            JsonContent.Create(new ReviewRequest(Guid.NewGuid(), n3Id1, ReviewQuality.ButtonGood, 850))));
        Assert.Equal(HttpStatusCode.OK, reviewResp.StatusCode);

        var afterReviewQueueResp = await host.Client.SendAsync(TestWebApiHost.WithBearer(
            HttpMethod.Post,
            "/api/v1/learning/start",
            n3Token,
            JsonContent.Create(new StartLearningRequest())));
        var afterReviewQueue = await afterReviewQueueResp.Content.ReadFromJsonAsync<DailyQueueDto>(TestWebApiHost.JsonOptions);
        Assert.Equal(1, afterReviewQueue!.NewCardsCount);
        Assert.Equal(1, afterReviewQueue.CompletedToday);
        Assert.Equal([n3Id2], afterReviewQueue.Items.Select(i => i.KanjiId));
    }

    /// <summary>
    /// Kiểm thử ma trận bảo mật, dữ liệu lỗi 400/401/404, vệ sinh PII trên Serilog và ánh xạ mã lỗi của LearningController.
    /// </summary>
    [Fact]
    [Trait("Requirement", "FR-004")]
    [Trait("Requirement", "NFR-002")]
    public async Task PostLearningStart_enforces_auth_validation_404_pii_hygiene_and_controller_error_mapping()
    {
        var sink = new InMemoryLogSink();
        await using var host = await TestWebApiHost.StartAsync(logSink: sink);

        const string password = "StrongPassword#2026";
        const string learnerEmail = "start-sec@renmei.vn";
        await host.SeedUserAsync(learnerEmail, password, RoleIds.User);
        var draftId = await SeedKanjiWithMediaAsync(host, "山", level: 5, status: KanjiStatus.Draft, hanViet: "sơn");
        var learnerAuth = await host.LoginAsync(learnerEmail, password);

        // 1. Chưa đăng nhập -> 401
        var unauthResp = await host.Client.PostAsJsonAsync("/api/v1/learning/start", new StartLearningRequest());
        Assert.Equal(HttpStatusCode.Unauthorized, unauthResp.StatusCode);

        // 2. Body null hoặc ID <= 0 -> 400 Bad Request ProblemDetails
        var nullBodyResp = await host.Client.SendAsync(TestWebApiHost.WithBearer(
            HttpMethod.Post,
            "/api/v1/learning/start",
            learnerAuth.AccessToken,
            new StringContent("null", Encoding.UTF8, "application/json")));
        Assert.Equal(HttpStatusCode.BadRequest, nullBodyResp.StatusCode);

        var badIdsResp = await host.Client.SendAsync(TestWebApiHost.WithBearer(
            HttpMethod.Post,
            "/api/v1/learning/start",
            learnerAuth.AccessToken,
            JsonContent.Create(new StartLearningRequest([0, -2]))));
        Assert.Equal(HttpStatusCode.BadRequest, badIdsResp.StatusCode);

        // 3. Kanji Draft hoặc không tồn tại -> 404 NotFound ProblemDetails
        var draftResp = await host.Client.SendAsync(TestWebApiHost.WithBearer(
            HttpMethod.Post,
            "/api/v1/learning/start",
            learnerAuth.AccessToken,
            JsonContent.Create(new StartLearningRequest([draftId]))));
        Assert.Equal(HttpStatusCode.NotFound, draftResp.StatusCode);

        var formatter = new RenderedCompactJsonFormatter();
        foreach (var evt in sink.Events)
        {
            using var sw = new StringWriter();
            formatter.Format(evt, sw);
            var line = sw.ToString();
            Assert.DoesNotContain(learnerEmail, line, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(password, line, StringComparison.Ordinal);
        }

        // 4. Unit test trực tiếp trên LearningController cho đủ 5 nhánh LearningError
        var fakeSvc = new FakeDailyQueueService();
        var controller = new LearningController(fakeSvc);

        var okResult = Assert.IsType<OkObjectResult>((await controller.StartLearning(new StartLearningRequest(), CancellationToken.None)).Result);
        Assert.Equal(StatusCodes.Status200OK, okResult.StatusCode);

        (LearningError Error, int ExpectedStatus, string ExpectedType)[] cases =
        [
            (LearningError.Unauthorized, StatusCodes.Status401Unauthorized, "auth-unauthorized"),
            (LearningError.KanjiLevelLocked, StatusCodes.Status403Forbidden, "kanji-level-locked"),
            (LearningError.KanjiNotFound, StatusCodes.Status404NotFound, "kanji-not-found"),
            (LearningError.DailyGoalExceeded, StatusCodes.Status400BadRequest, "daily-new-goal-exceeded"),
            (LearningError.InvalidInput, StatusCodes.Status400BadRequest, "validation-error")
        ];

        foreach (var (error, expectedStatus, expectedType) in cases)
        {
            fakeSvc.NextResult = new(default, error, "detail");
            var errResult = Assert.IsType<ObjectResult>((await controller.StartLearning(new StartLearningRequest(), CancellationToken.None)).Result);
            Assert.Equal(expectedStatus, errResult.StatusCode);
            Assert.Equal(expectedType, Assert.IsType<ProblemDetails>(errResult.Value).Type);
        }
    }

    /// <summary>
    /// Kiểm thử toàn luồng HTTP GET /api/v1/queue/today (QueueController):
    /// Tự động gom thẻ ôn + thẻ mới theo múi giờ người học, tạm dừng nạp thẻ mới khi tồn đọng chạm ngưỡng quá tải (15 thẻ quá hạn cho mục tiêu 4),
    /// phục hồi nạp đủ 4 thẻ mới sau khi học viên giải quyết tồn đọng qua POST /api/v1/reviews và đồng bộ bảng DailyQueues.
    /// </summary>
    [Fact]
    [Trait("Requirement", "FR-004")]
    public async Task GetQueueToday_combines_reviews_and_new_cards_adjusts_for_overdue_backlog_and_syncs_with_PostReviews_over_HTTP()
    {
        var clock = new MutableTimeProvider(new DateTimeOffset(2026, 12, 13, 9, 0, 0, TimeSpan.Zero));
        await using var host = await TestWebApiHost.StartAsync(clock: clock);

        var learner = await host.SeedUserWithTimeZoneAsync("queue-today@renmei.vn", "StrongPassword#2026", "Asia/Ho_Chi_Minh", RoleIds.User);
        await ConfigureLearnerLevelAndGoalAsync(host, learner.Id, currentLevel: 5, dailyNewCardGoal: 4);

        var kanjiIds = new List<int>();
        for (var i = 0; i < 22; i++)
        {
            var ch = char.ConvertFromUtf32(0x5100 + i);
            kanjiIds.Add(await SeedKanjiWithMediaAsync(host, ch, level: 5, hanViet: $"tự {i}"));
        }

        // Gieo sẵn 15 thẻ quá hạn từ 3 ngày trước (chạm trần quá tải MinOverdueHardThreshold = 15 của mục tiêu 4)
        using (var seedScope = host.Services.CreateScope())
        {
            var db = seedScope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var pastStudyDate = new DateOnly(2026, 12, 9);
            var pastUtc = new DateTime(2026, 12, 9, 8, 0, 0, DateTimeKind.Utc);

            foreach (var id in kanjiIds.Take(15))
            {
                var p = new UserKanjiProgress(learner.Id, id);
                var log = p.RecordReview(Guid.NewGuid(), ReviewQuality.ButtonGood, 800, pastStudyDate, pastUtc);
                db.UserKanjiProgress.Add(p);
                db.ReviewLogs.Add(log);
            }

            await db.SaveChangesAsync();
        }

        var nowWallUtc = DateTime.UtcNow;
        var token = host.CreateCustomAccessToken(learner.Id, nowWallUtc.AddMinutes(-1), nowWallUtc.AddHours(1), RoleNames.User);

        // 1. Mở GET /api/v1/queue/today khi đang tồn đọng 15 thẻ quá hạn -> newCardsCount bị điều chỉnh về 0
        var throttledResp = await host.Client.SendAsync(TestWebApiHost.WithBearer(HttpMethod.Get, "/api/v1/queue/today", token));
        Assert.Equal(HttpStatusCode.OK, throttledResp.StatusCode);
        var throttledQueue = await throttledResp.Content.ReadFromJsonAsync<DailyQueueDto>(TestWebApiHost.JsonOptions);
        Assert.NotNull(throttledQueue);
        Assert.Equal(new DateOnly(2026, 12, 13), throttledQueue.Date);
        Assert.Equal(15, throttledQueue.ReviewCardsCount);
        Assert.Equal(0, throttledQueue.NewCardsCount);
        Assert.All(throttledQueue.Items, item => Assert.Equal(QueueItemKind.Overdue, item.Kind));

        // 2. Học viên ôn 11 thẻ quá hạn qua POST /api/v1/reviews -> tồn đọng chỉ còn 4 (<= ngưỡng mềm 5)
        foreach (var id in kanjiIds.Take(11))
        {
            var revResp = await host.Client.SendAsync(TestWebApiHost.WithBearer(
                HttpMethod.Post,
                "/api/v1/reviews",
                token,
                JsonContent.Create(new ReviewRequest(Guid.NewGuid(), id, ReviewQuality.ButtonGood, 750))));
            Assert.Equal(HttpStatusCode.OK, revResp.StatusCode);
        }

        // 3. Gọi lại GET /api/v1/queue/today -> tự động nạp bù đủ 4 thẻ mới, xếp sau 4 thẻ quá hạn còn lại
        var recoveredResp = await host.Client.SendAsync(TestWebApiHost.WithBearer(HttpMethod.Get, "/api/v1/queue/today", token));
        Assert.Equal(HttpStatusCode.OK, recoveredResp.StatusCode);
        var recoveredQueue = await recoveredResp.Content.ReadFromJsonAsync<DailyQueueDto>(TestWebApiHost.JsonOptions);
        Assert.NotNull(recoveredQueue);
        Assert.Equal(4, recoveredQueue.ReviewCardsCount);
        Assert.Equal(4, recoveredQueue.NewCardsCount);
        Assert.Equal(11, recoveredQueue.CompletedToday);
        Assert.Equal(
            [QueueItemKind.Overdue, QueueItemKind.Overdue, QueueItemKind.Overdue, QueueItemKind.Overdue, QueueItemKind.New, QueueItemKind.New, QueueItemKind.New, QueueItemKind.New],
            recoveredQueue.Items.Select(i => i.Kind));

        // 4. Chấm 1 thẻ mới qua POST /api/v1/reviews -> phản hồi cập nhật tức thì remainingNew = 3, remainingReview = 4 (FR-004 AC-02)
        var firstNewId = recoveredQueue.Items[4].KanjiId;
        var newCardReviewResp = await host.Client.SendAsync(TestWebApiHost.WithBearer(
            HttpMethod.Post,
            "/api/v1/reviews",
            token,
            JsonContent.Create(new ReviewRequest(Guid.NewGuid(), firstNewId, ReviewQuality.ButtonGood, 820))));
        Assert.Equal(HttpStatusCode.OK, newCardReviewResp.StatusCode);
        var newCardResult = await newCardReviewResp.Content.ReadFromJsonAsync<ReviewResultDto>(TestWebApiHost.JsonOptions);
        Assert.Equal(3, newCardResult!.RemainingNew);
        Assert.Equal(4, newCardResult.RemainingReview);

        using (var verifyScope = host.Services.CreateScope())
        {
            var db = verifyScope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var savedDailyQueue = await db.DailyQueues.AsNoTracking().SingleAsync(q => q.UserId == learner.Id && q.Date == new DateOnly(2026, 12, 13));
            Assert.Equal(3, savedDailyQueue.NewCardsCount);
            Assert.Equal(4, savedDailyQueue.ReviewCardsCount);
            Assert.Equal(12, savedDailyQueue.CompletedCount);
        }

        // 5. Unit test trực tiếp trên QueueController cho nhánh 200 / 401 / 400
        var fakeQueueSvc = new FakeDailyQueueService();
        var queueController = new QueueController(fakeQueueSvc);
        Assert.IsType<OkObjectResult>((await queueController.GetTodayQueue(CancellationToken.None)).Result);

        fakeQueueSvc.NextResult = new(default, LearningError.Unauthorized, "unauth");
        var unauthObj = Assert.IsType<ObjectResult>((await queueController.GetTodayQueue(CancellationToken.None)).Result);
        Assert.Equal(StatusCodes.Status401Unauthorized, unauthObj.StatusCode);

        fakeQueueSvc.NextResult = new(default, LearningError.InvalidInput, "bad");
        var badObj = Assert.IsType<ObjectResult>((await queueController.GetTodayQueue(CancellationToken.None)).Result);
        Assert.Equal(StatusCodes.Status400BadRequest, badObj.StatusCode);
    }

    /// <summary>
    /// Kiểm thử tích hợp HTTP xuyên suốt nhiều ngày cho FR-004 AC-03:
    /// Sang ngày mới, GET /api/v1/queue/today trả về đúng thứ tự ưu tiên:
    /// Toàn bộ chữ quá hạn / bị bấm "Quên" từ ngày cũ (Overdue) -> Bài ôn đúng hạn hôm nay (Review) -> Chữ mới theo đúng mục tiêu ngày (New).
    /// </summary>
    [Fact]
    [Trait("Requirement", "FR-004")]
    public async Task GetQueueToday_on_new_day_rollover_orders_Overdue_and_Forgotten_before_DueToday_Reviews_before_DailyGoal_New_cards_over_HTTP()
    {
        var clock = new MutableTimeProvider(new DateTimeOffset(2026, 12, 16, 9, 0, 0, TimeSpan.Zero));
        await using var host = await TestWebApiHost.StartAsync(clock: clock);

        var learner = await host.SeedUserWithTimeZoneAsync("ac03-http@renmei.vn", "StrongPassword#2026", "UTC", RoleIds.User);
        await ConfigureLearnerLevelAndGoalAsync(host, learner.Id, currentLevel: 5, dailyNewCardGoal: 2);

        var k1 = await SeedKanjiWithMediaAsync(host, "一", level: 5, hanViet: "nhất");
        var k2 = await SeedKanjiWithMediaAsync(host, "二", level: 5, hanViet: "nhị");
        var k3 = await SeedKanjiWithMediaAsync(host, "三", level: 5, hanViet: "tam");
        var k4 = await SeedKanjiWithMediaAsync(host, "四", level: 5, hanViet: "tứ");
        var k5 = await SeedKanjiWithMediaAsync(host, "五", level: 5, hanViet: "ngũ");
        var k6 = await SeedKanjiWithMediaAsync(host, "六", level: 5, hanViet: "lục");

        var wallNow = DateTime.UtcNow;
        var token = host.CreateCustomAccessToken(learner.Id, wallNow.AddMinutes(-1), wallNow.AddHours(1), RoleNames.User);

        // Ngày 16/12: Học viên ôn k1 (Nhớ -> hẹn 17/12, nếu bỏ lỡ 17/12 sang 18/12 sẽ thành quá hạn!)
        using var r1 = await host.Client.SendAsync(TestWebApiHost.WithBearer(
            HttpMethod.Post,
            "/api/v1/reviews",
            token,
            JsonContent.Create(new ReviewRequest(Guid.NewGuid(), k1, ReviewQuality.ButtonGood, 800))));
        Assert.Equal(HttpStatusCode.OK, r1.StatusCode);

        // Ngày 17/12: Học viên KHÔNG ôn k1 (để k1 thành quá hạn ngày 17/12), bấm "Quên" cho k2 (tồn sang ngày mai) và bấm "Nhớ" cho k3 (hẹn đúng hạn ngày 18/12)
        clock.CurrentUtcNow = new DateTimeOffset(2026, 12, 17, 10, 0, 0, TimeSpan.Zero);

        using var r2Forgot = await host.Client.SendAsync(TestWebApiHost.WithBearer(
            HttpMethod.Post,
            "/api/v1/reviews",
            token,
            JsonContent.Create(new ReviewRequest(Guid.NewGuid(), k2, ReviewQuality.ButtonForgot, 1500))));
        Assert.Equal(HttpStatusCode.OK, r2Forgot.StatusCode);

        using var r3DueTomorrow = await host.Client.SendAsync(TestWebApiHost.WithBearer(
            HttpMethod.Post,
            "/api/v1/reviews",
            token,
            JsonContent.Create(new ReviewRequest(Guid.NewGuid(), k3, ReviewQuality.ButtonGood, 850))));
        Assert.Equal(HttpStatusCode.OK, r3DueTomorrow.StatusCode);

        // Bước sang ngày mới 18/12: học viên mở app gọi GET /api/v1/queue/today
        clock.CurrentUtcNow = new DateTimeOffset(2026, 12, 18, 8, 30, 0, TimeSpan.Zero);
        using var queueRes = await host.Client.SendAsync(TestWebApiHost.WithBearer(HttpMethod.Get, "/api/v1/queue/today", token));
        Assert.Equal(HttpStatusCode.OK, queueRes.StatusCode);

        var queue = await queueRes.Content.ReadFromJsonAsync<DailyQueueDto>(TestWebApiHost.JsonOptions);
        Assert.NotNull(queue);
        Assert.Equal(new DateOnly(2026, 12, 18), queue.Date);
        Assert.Equal(2, queue.DailyGoal);
        Assert.Equal(3, queue.ReviewCardsCount); // k1 (quá hạn) + k2 (quên từ hôm qua) + k3 (đúng hạn hôm nay)
        Assert.Equal(2, queue.NewCardsCount);    // k4, k5 theo đúng hạn mức DailyNewCardGoal = 2 (k6 chưa được mở!)

        Assert.Equal(
            [QueueItemKind.Overdue, QueueItemKind.Overdue, QueueItemKind.Review, QueueItemKind.New, QueueItemKind.New],
            queue.Items.Select(i => i.Kind));
        // Cùng DueDate = 17/12 trong nhóm Overdue: k2 (bấm Quên, LapseCount = 1) được ưu tiên lên trước k1 (LapseCount = 0), tiếp theo là k3 (Review 18/12) và k4, k5 (New)
        Assert.Equal([k2, k1, k3, k4, k5], queue.Items.Select(i => i.KanjiId));
        Assert.DoesNotContain(queue.Items, i => i.KanjiId == k6);
    }
}
