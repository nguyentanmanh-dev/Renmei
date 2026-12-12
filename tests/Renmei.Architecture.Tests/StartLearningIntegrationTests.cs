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
}
