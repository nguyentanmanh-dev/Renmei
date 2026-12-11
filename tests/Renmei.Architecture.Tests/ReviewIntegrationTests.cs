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
using Renmei.WebApi.ErrorHandling;
using Renmei.WebApi.Logging;
using Serilog.Core;
using Serilog.Events;
using Serilog.Formatting.Compact;

namespace Renmei.Architecture.Tests;

public sealed class ReviewIntegrationTests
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

    private sealed class FakeSm2EngineService : ISm2EngineService
    {
        public LearningResult<ReviewResultDto> NextSingleResult { get; set; } =
            new(new ReviewResultDto(1, KanjiProgressState.Learning, 1, 2.5, new DateOnly(2026, 12, 12)));

        public LearningResult<ReviewBatchResultDto> NextBatchResult { get; set; } =
            new(new ReviewBatchResultDto([]));

        public Task<LearningResult<ReviewResultDto>> SubmitReviewAsync(ReviewRequest request, CancellationToken ct = default)
            => Task.FromResult(NextSingleResult);

        public Task<LearningResult<ReviewBatchResultDto>> SubmitBatchAsync(ReviewBatchRequest request, CancellationToken ct = default)
            => Task.FromResult(NextBatchResult);
    }

    private static async Task<int> SeedKanjiAsync(
        TestWebApiHost host,
        string character,
        KanjiStatus status = KanjiStatus.Published,
        int level = 5,
        string hanViet = "nhật")
    {
        using var scope = host.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        var kanji = new Kanji(character, level, 1, null, new DateTime(2026, 11, 1, 0, 0, 0, DateTimeKind.Utc));
        typeof(Kanji).GetProperty(nameof(Kanji.Status))!.SetValue(kanji, status);
        kanji.ReplaceMeanings([new KanjiMeaning(0, MeaningType.HanViet, hanViet, isPrimary: true, sortOrder: 0)]);

        db.Kanji.Add(kanji);
        await db.SaveChangesAsync();
        return kanji.Id;
    }

    /// <summary>
    /// Kiểm thử toàn luồng HTTP POST /api/v1/reviews qua nhiều ngày học theo múi giờ Asia/Ho_Chi_Minh:
    /// Tính chính xác nextReviewDate, intervalDays, easeFactor, state (New -> Learning -> Review -> Mastered -> Learning khi Quên),
    /// remainingReview và đồng bộ ngay sang GET /api/v1/kanji/{id}.
    /// </summary>
    [Fact]
    [Trait("Requirement", "FR-003")]
    [Trait("Requirement", "FR-005")]
    public async Task PostReviews_computes_next_review_schedule_across_multi_day_SM2_lifecycle_and_syncs_KanjiDetail_over_HTTP()
    {
        // 16:50:00 UTC ngày 11/12/2026 = 23:50:00 giờ Việt Nam (UTC+7) -> ngày học 11/12/2026
        var clock = new MutableTimeProvider(new DateTimeOffset(2026, 12, 11, 16, 50, 0, TimeSpan.Zero));
        await using var host = await TestWebApiHost.StartAsync(clock: clock);

        var learner = await host.SeedUserWithTimeZoneAsync(
            "learner-vn@renmei.vn",
            "StrongPassword#2026",
            "Asia/Ho_Chi_Minh",
            RoleIds.User);
        var kanjiId = await SeedKanjiAsync(host, "日", KanjiStatus.Published, level: 5, hanViet: "nhật");

        var nowWallUtc = DateTime.UtcNow;
        var token = host.CreateCustomAccessToken(learner.Id, nowWallUtc.AddMinutes(-1), nowWallUtc.AddHours(1), RoleNames.User);

        // 1. Lượt ôn 1 (23:50 ngày 11/12 giờ VN, bấm Nhớ = 4): Interval = 1 ngày -> nextReviewDate = 2026-12-12
        var resp1 = await host.Client.SendAsync(TestWebApiHost.WithBearer(
            HttpMethod.Post,
            "/api/v1/reviews",
            token,
            JsonContent.Create(new ReviewRequest(Guid.NewGuid(), kanjiId, ReviewQuality.ButtonGood, TimeTakenMs: 1120))));
        Assert.Equal(HttpStatusCode.OK, resp1.StatusCode);

        var rawJson1 = await resp1.Content.ReadAsStringAsync();
        using (var doc1 = JsonDocument.Parse(rawJson1))
        {
            var root = doc1.RootElement;
            Assert.Equal(kanjiId, root.GetProperty("kanjiId").GetInt32());
            Assert.Equal("Learning", root.GetProperty("state").GetString());
            Assert.Equal(1, root.GetProperty("intervalDays").GetInt32());
            Assert.Equal(2.5, root.GetProperty("easeFactor").GetDouble());
            Assert.Equal("2026-12-12", root.GetProperty("nextReviewDate").GetString());
            Assert.False(root.GetProperty("duplicate").GetBoolean());
            Assert.Equal(0, root.GetProperty("remainingReview").GetInt32());
        }

        // 2. Bước qua nửa đêm sang 00:10 ngày 12/12 giờ VN (17:10 UTC ngày 11/12), bấm Dễ = 5:
        // Interval = 6 ngày, EF = 2.60 -> nextReviewDate = 2026-12-18, State = Review
        clock.CurrentUtcNow = new DateTimeOffset(2026, 12, 11, 17, 10, 0, TimeSpan.Zero);
        var resp2 = await host.Client.SendAsync(TestWebApiHost.WithBearer(
            HttpMethod.Post,
            "/api/v1/reviews",
            token,
            JsonContent.Create(new ReviewRequest(Guid.NewGuid(), kanjiId, ReviewQuality.ButtonEasy, TimeTakenMs: 740))));
        Assert.Equal(HttpStatusCode.OK, resp2.StatusCode);

        var body2 = await resp2.Content.ReadFromJsonAsync<ReviewResultDto>(TestWebApiHost.JsonOptions);
        Assert.NotNull(body2);
        Assert.Equal(KanjiProgressState.Review, body2.State);
        Assert.Equal(6, body2.IntervalDays);
        Assert.Equal(2.6, body2.EaseFactor);
        Assert.Equal(new DateOnly(2026, 12, 18), body2.NextReviewDate);
        Assert.False(body2.Duplicate);
        Assert.Equal(0, body2.RemainingReview);

        // 3. Ôn trễ N = 4 ngày vào ngày 22/12/2026 (hạn cũ 18/12), bấm Nhớ = 4:
        // Interval = round((6 + 4) * 2.6) = 26 (>= 21 & Repetitions = 3 >= 3) -> Mastered, nextReviewDate = 2027-01-17
        clock.CurrentUtcNow = new DateTimeOffset(2026, 12, 22, 9, 0, 0, TimeSpan.Zero);
        var resp3 = await host.Client.SendAsync(TestWebApiHost.WithBearer(
            HttpMethod.Post,
            "/api/v1/reviews",
            token,
            JsonContent.Create(new ReviewRequest(Guid.NewGuid(), kanjiId, ReviewQuality.ButtonGood, TimeTakenMs: 980))));
        Assert.Equal(HttpStatusCode.OK, resp3.StatusCode);

        var body3 = await resp3.Content.ReadFromJsonAsync<ReviewResultDto>(TestWebApiHost.JsonOptions);
        Assert.NotNull(body3);
        Assert.Equal(KanjiProgressState.Mastered, body3.State);
        Assert.Equal(26, body3.IntervalDays);
        Assert.Equal(2.6, body3.EaseFactor);
        Assert.Equal(new DateOnly(2027, 1, 17), body3.NextReviewDate);

        // Kiểm chứng GET /api/v1/kanji/{id} phản ánh đúng trạng thái Mastered của học viên
        var detailResp = await host.Client.SendAsync(TestWebApiHost.WithBearer(HttpMethod.Get, $"/api/v1/kanji/{kanjiId}", token));
        Assert.Equal(HttpStatusCode.OK, detailResp.StatusCode);
        var detailBody = await detailResp.Content.ReadFromJsonAsync<KanjiDetailDto>(TestWebApiHost.JsonOptions);
        Assert.NotNull(detailBody);
        Assert.Equal(KanjiProgressState.Mastered, detailBody.State);

        // 4. Tới hạn 17/01/2027 bấm Quên = 1: hạ ngay về Learning, EF = 2.06, nextReviewDate ngay trong ngày (remainingReview = 1)
        clock.CurrentUtcNow = new DateTimeOffset(2027, 1, 17, 8, 0, 0, TimeSpan.Zero);
        var resp4 = await host.Client.SendAsync(TestWebApiHost.WithBearer(
            HttpMethod.Post,
            "/api/v1/reviews",
            token,
            JsonContent.Create(new ReviewRequest(Guid.NewGuid(), kanjiId, ReviewQuality.ButtonForgot, TimeTakenMs: 2150))));
        Assert.Equal(HttpStatusCode.OK, resp4.StatusCode);

        var body4 = await resp4.Content.ReadFromJsonAsync<ReviewResultDto>(TestWebApiHost.JsonOptions);
        Assert.NotNull(body4);
        Assert.Equal(KanjiProgressState.Learning, body4.State);
        Assert.Equal(1, body4.IntervalDays);
        Assert.Equal(2.06, body4.EaseFactor);
        Assert.Equal(new DateOnly(2027, 1, 17), body4.NextReviewDate);
        Assert.Equal(1, body4.RemainingReview);

        using var scope = host.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.Equal(4, await db.ReviewLogs.CountAsync());
    }

    /// <summary>
    /// Kiểm thử tính idempotent qua HTTP POST /api/v1/reviews:
    /// Gửi lặp lại tuần tự hoặc bắn đồng thời cùng ClientEventId không bao giờ tạo bản ghi ReviewLogs thứ hai
    /// hay làm nhảy lịch ôn kế tiếp; dùng lại ClientEventId cho chữ khác hoặc người dùng khác trả 409 Conflict.
    /// </summary>
    [Fact]
    [Trait("Requirement", "FR-003")]
    [Trait("Requirement", "NFR-003")]
    public async Task PostReviews_is_idempotent_on_duplicate_retries_and_concurrent_burst_and_returns_409_on_context_mismatch()
    {
        var clock = new MutableTimeProvider(new DateTimeOffset(2026, 12, 11, 9, 0, 0, TimeSpan.Zero));
        await using var host = await TestWebApiHost.StartAsync(clock: clock);

        const string password = "StrongPassword#2026";
        var userA = await host.SeedUserWithTimeZoneAsync("idemp-a@renmei.vn", password, "Asia/Ho_Chi_Minh", RoleIds.User);
        var userB = await host.SeedUserWithTimeZoneAsync("idemp-b@renmei.vn", password, "Asia/Ho_Chi_Minh", RoleIds.User);
        var kanji1Id = await SeedKanjiAsync(host, "月", KanjiStatus.Published, hanViet: "nguyệt");
        var kanji2Id = await SeedKanjiAsync(host, "火", KanjiStatus.Published, hanViet: "hỏa");

        var nowWallUtc = DateTime.UtcNow;
        var tokenA = host.CreateCustomAccessToken(userA.Id, nowWallUtc.AddMinutes(-1), nowWallUtc.AddHours(1), RoleNames.User);
        var tokenB = host.CreateCustomAccessToken(userB.Id, nowWallUtc.AddMinutes(-1), nowWallUtc.AddHours(1), RoleNames.User);

        // 1. Gửi lặp tuần tự 3 lần cùng ClientEventId
        var retryEventId = Guid.NewGuid();
        var firstResp = await host.Client.SendAsync(TestWebApiHost.WithBearer(
            HttpMethod.Post,
            "/api/v1/reviews",
            tokenA,
            JsonContent.Create(new ReviewRequest(retryEventId, kanji1Id, ReviewQuality.ButtonGood, 900))));
        Assert.Equal(HttpStatusCode.OK, firstResp.StatusCode);
        var firstBody = await firstResp.Content.ReadFromJsonAsync<ReviewResultDto>(TestWebApiHost.JsonOptions);
        Assert.False(firstBody!.Duplicate);
        Assert.Equal(1, firstBody.IntervalDays);
        Assert.Equal(new DateOnly(2026, 12, 12), firstBody.NextReviewDate);

        for (var i = 0; i < 2; i++)
        {
            var dupResp = await host.Client.SendAsync(TestWebApiHost.WithBearer(
                HttpMethod.Post,
                "/api/v1/reviews",
                tokenA,
                JsonContent.Create(new ReviewRequest(retryEventId, kanji1Id, ReviewQuality.ButtonGood, 900))));
            Assert.Equal(HttpStatusCode.OK, dupResp.StatusCode);
            var dupBody = await dupResp.Content.ReadFromJsonAsync<ReviewResultDto>(TestWebApiHost.JsonOptions);
            Assert.True(dupBody!.Duplicate);
            Assert.Equal(1, dupBody.IntervalDays);
            Assert.Equal(new DateOnly(2026, 12, 12), dupBody.NextReviewDate);
        }

        // 2. Bắn song song 6 request cùng một ClientEventId mới cho kanji2Id
        var burstEventId = Guid.NewGuid();
        var burstTasks = Enumerable.Range(0, 6)
            .Select(_ => host.Client.SendAsync(TestWebApiHost.WithBearer(
                HttpMethod.Post,
                "/api/v1/reviews",
                tokenA,
                JsonContent.Create(new ReviewRequest(burstEventId, kanji2Id, ReviewQuality.ButtonEasy, 650)))))
            .ToArray();

        var burstResponses = await Task.WhenAll(burstTasks);
        foreach (var resp in burstResponses)
        {
            Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
            var body = await resp.Content.ReadFromJsonAsync<ReviewResultDto>(TestWebApiHost.JsonOptions);
            Assert.NotNull(body);
            Assert.Equal(1, body.IntervalDays);
            Assert.Equal(2.6, body.EaseFactor);
            Assert.Equal(new DateOnly(2026, 12, 12), body.NextReviewDate);
        }

        // 3. Tái sử dụng retryEventId cho chữ Kanji khác hoặc từ tài khoản User B -> 409 Conflict ProblemDetails
        var crossKanjiResp = await host.Client.SendAsync(TestWebApiHost.WithBearer(
            HttpMethod.Post,
            "/api/v1/reviews",
            tokenA,
            JsonContent.Create(new ReviewRequest(retryEventId, kanji2Id, ReviewQuality.ButtonGood, 900))));
        Assert.Equal(HttpStatusCode.Conflict, crossKanjiResp.StatusCode);
        Assert.Equal("application/problem+json", crossKanjiResp.Content.Headers.ContentType?.MediaType);
        var crossKanjiProblem = await crossKanjiResp.Content.ReadFromJsonAsync<ProblemDetails>(TestWebApiHost.JsonOptions);
        Assert.Equal("review-client-event-conflict", crossKanjiProblem!.Type);

        var crossUserResp = await host.Client.SendAsync(TestWebApiHost.WithBearer(
            HttpMethod.Post,
            "/api/v1/reviews",
            tokenB,
            JsonContent.Create(new ReviewRequest(retryEventId, kanji1Id, ReviewQuality.ButtonGood, 900))));
        Assert.Equal(HttpStatusCode.Conflict, crossUserResp.StatusCode);

        using var scope = host.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.Equal(1, await db.ReviewLogs.CountAsync(r => r.ClientEventId == retryEventId));
        Assert.Equal(1, await db.ReviewLogs.CountAsync(r => r.ClientEventId == burstEventId));
        Assert.Equal(2, await db.ReviewLogs.CountAsync());
    }

    /// <summary>
    /// Kiểm thử xác thực, phân quyền tài khoản hoạt động, chống ngầm chấm 0 điểm khi JSON thiếu trường rating,
    /// gom lỗi FluentValidation camelCase, 404 cho Kanji chưa Published và không lộ PII trên Serilog.
    /// </summary>
    [Fact]
    [Trait("Requirement", "FR-003")]
    [Trait("Requirement", "NFR-002")]
    public async Task PostReviews_enforces_authentication_missing_rating_protection_validation_404_and_pii_hygiene()
    {
        var sink = new InMemoryLogSink();
        await using var host = await TestWebApiHost.StartAsync(logSink: sink);

        const string password = "StrongPassword#2026";
        const string learnerEmail = "review-sec@renmei.vn";
        await host.SeedUserAsync("admin-sec@renmei.vn", password, RoleIds.Admin);
        var learner = await host.SeedUserAsync(learnerEmail, password, RoleIds.User);
        var lockedLearner = await host.SeedUserAsync("locked-sec@renmei.vn", password, RoleIds.User);

        var publishedKanjiId = await SeedKanjiAsync(host, "水", KanjiStatus.Published, hanViet: "thủy");
        var draftKanjiId = await SeedKanjiAsync(host, "木", KanjiStatus.Draft, hanViet: "mộc");

        var adminAuth = await host.LoginAsync("admin-sec@renmei.vn", password);
        var learnerAuth = await host.LoginAsync(learnerEmail, password);
        var lockedBeforeLockAuth = await host.LoginAsync("locked-sec@renmei.vn", password);

        // Khóa tài khoản lockedLearner khi JWT vẫn còn hạn
        var lockResp = await host.Client.SendAsync(TestWebApiHost.WithBearer(
            HttpMethod.Patch,
            $"/api/v1/admin/users/{lockedLearner.Id}/status",
            adminAuth.AccessToken,
            JsonContent.Create(new { status = "Locked" })));
        Assert.Equal(HttpStatusCode.OK, lockResp.StatusCode);

        // 1. Chưa đăng nhập -> 401 Unauthorized
        var unauthResp = await host.Client.PostAsJsonAsync(
            "/api/v1/reviews",
            new ReviewRequest(Guid.NewGuid(), publishedKanjiId, 4, 800));
        Assert.Equal(HttpStatusCode.Unauthorized, unauthResp.StatusCode);

        // 2. Tài khoản vừa bị khóa dù JWT còn hạn -> 401 Unauthorized
        var lockedReviewResp = await host.Client.SendAsync(TestWebApiHost.WithBearer(
            HttpMethod.Post,
            "/api/v1/reviews",
            lockedBeforeLockAuth.AccessToken,
            JsonContent.Create(new ReviewRequest(Guid.NewGuid(), publishedKanjiId, 4, 800))));
        Assert.Equal(HttpStatusCode.Unauthorized, lockedReviewResp.StatusCode);

        // 3. JSON thiếu trường bắt buộc "rating": phải chặn 400 Bad Request, TUYỆT ĐỐI không ngầm hiểu là rating = 0 (Quên)
        var missingRatingJson = $"{{\"clientEventId\":\"{Guid.NewGuid()}\",\"kanjiId\":{publishedKanjiId}}}";
        var missingRatingResp = await host.Client.SendAsync(TestWebApiHost.WithBearer(
            HttpMethod.Post,
            "/api/v1/reviews",
            learnerAuth.AccessToken,
            new StringContent(missingRatingJson, Encoding.UTF8, "application/json")));
        Assert.Equal(HttpStatusCode.BadRequest, missingRatingResp.StatusCode);
        Assert.Equal("application/problem+json", missingRatingResp.Content.Headers.ContentType?.MediaType);

        // Ngược lại, JSON gửi tường minh "rating": 0 hợp lệ -> 200 OK
        var explicitZeroJson = $"{{\"clientEventId\":\"{Guid.NewGuid()}\",\"kanjiId\":{publishedKanjiId},\"rating\":0}}";
        var explicitZeroResp = await host.Client.SendAsync(TestWebApiHost.WithBearer(
            HttpMethod.Post,
            "/api/v1/reviews",
            learnerAuth.AccessToken,
            new StringContent(explicitZeroJson, Encoding.UTF8, "application/json")));
        Assert.Equal(HttpStatusCode.OK, explicitZeroResp.StatusCode);

        // 4. Nhiều trường không hợp lệ -> 400 ProblemDetails với đầy đủ khóa lỗi camelCase và correlationId
        var badReq = TestWebApiHost.WithBearer(
            HttpMethod.Post,
            "/api/v1/reviews",
            learnerAuth.AccessToken,
            JsonContent.Create(new ReviewRequest(Guid.Empty, KanjiId: 0, Rating: 9, TimeTakenMs: -15)));
        badReq.Headers.Add(CorrelationIdMiddleware.HeaderName, "corr-review-val-01");

        var badResp = await host.Client.SendAsync(badReq);
        Assert.Equal(HttpStatusCode.BadRequest, badResp.StatusCode);
        Assert.Equal("application/problem+json", badResp.Content.Headers.ContentType?.MediaType);
        using (var doc = JsonDocument.Parse(await badResp.Content.ReadAsStringAsync()))
        {
            Assert.Equal(ProblemDetailsHelper.ValidationErrorType, doc.RootElement.GetProperty("type").GetString());
            Assert.Equal("corr-review-val-01", doc.RootElement.GetProperty("correlationId").GetString());
            var errors = doc.RootElement.GetProperty("errors");
            Assert.True(errors.TryGetProperty("clientEventId", out _));
            Assert.True(errors.TryGetProperty("kanjiId", out _));
            Assert.True(errors.TryGetProperty("rating", out _));
            Assert.True(errors.TryGetProperty("timeTakenMs", out _));
        }

        // 5. Kanji Draft hoặc không tồn tại -> 404 NotFound ProblemDetails
        var draftResp = await host.Client.SendAsync(TestWebApiHost.WithBearer(
            HttpMethod.Post,
            "/api/v1/reviews",
            learnerAuth.AccessToken,
            JsonContent.Create(new ReviewRequest(Guid.NewGuid(), draftKanjiId, 4, 800))));
        Assert.Equal(HttpStatusCode.NotFound, draftResp.StatusCode);
        var draftProblem = await draftResp.Content.ReadFromJsonAsync<ProblemDetails>(TestWebApiHost.JsonOptions);
        Assert.Equal("kanji-not-found", draftProblem!.Type);

        var missingKanjiResp = await host.Client.SendAsync(TestWebApiHost.WithBearer(
            HttpMethod.Post,
            "/api/v1/reviews",
            learnerAuth.AccessToken,
            JsonContent.Create(new ReviewRequest(Guid.NewGuid(), 999_999, 4, 800))));
        Assert.Equal(HttpStatusCode.NotFound, missingKanjiResp.StatusCode);

        // Chỉ có duy nhất 1 lượt explicitZeroJson thành công được lưu vào ReviewLogs
        using (var scope = host.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            Assert.Equal(1, await db.ReviewLogs.CountAsync());
        }

        var formatter = new RenderedCompactJsonFormatter();
        foreach (var evt in sink.Events)
        {
            using var sw = new StringWriter();
            formatter.Format(evt, sw);
            var line = sw.ToString();
            Assert.DoesNotContain(learnerEmail, line, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(password, line, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// Kiểm thử đơn vị cô lập trên ReviewController đảm bảo ánh xạ đầy đủ mọi mã lỗi LearningError sang HTTP ProblemDetails.
    /// </summary>
    [Fact]
    [Trait("Requirement", "FR-003")]
    public async Task ReviewController_maps_all_LearningError_codes_to_expected_ProblemDetails()
    {
        var fakeService = new FakeSm2EngineService();
        var sut = new ReviewController(fakeService);
        var sampleReq = new ReviewRequest(Guid.NewGuid(), 1, 4, 800);

        var okAction = await sut.SubmitReview(sampleReq, CancellationToken.None);
        var okResult = Assert.IsType<OkObjectResult>(okAction.Result);
        Assert.Equal(StatusCodes.Status200OK, okResult.StatusCode);

        (LearningError Error, int ExpectedStatus, string ExpectedType)[] cases =
        [
            (LearningError.Unauthorized, StatusCodes.Status401Unauthorized, "auth-unauthorized"),
            (LearningError.KanjiNotFound, StatusCodes.Status404NotFound, "kanji-not-found"),
            (LearningError.ClientEventConflict, StatusCodes.Status409Conflict, "review-client-event-conflict"),
            (LearningError.InvalidInput, StatusCodes.Status400BadRequest, "validation-error")
        ];

        foreach (var (error, expectedStatus, expectedType) in cases)
        {
            fakeService.NextSingleResult = new(default, error, "detail-msg");
            var errAction = await sut.SubmitReview(sampleReq, CancellationToken.None);
            var objResult = Assert.IsType<ObjectResult>(errAction.Result);
            Assert.Equal(expectedStatus, objResult.StatusCode);

            var problem = Assert.IsType<ProblemDetails>(objResult.Value);
            Assert.Equal(expectedType, problem.Type);
            Assert.Equal("detail-msg", problem.Detail);
        }
    }
}
