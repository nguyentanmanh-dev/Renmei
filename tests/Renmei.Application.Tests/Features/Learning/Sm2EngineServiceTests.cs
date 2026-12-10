using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging;
using Renmei.Application.Abstractions;
using Renmei.Application.Features.Kanji;
using Renmei.Application.Features.Learning;
using Renmei.Application.Tests.Support;
using Renmei.Domain.Content;
using Renmei.Domain.Enums;
using Renmei.Domain.Learning;
using Renmei.Domain.Users;
using Renmei.Infrastructure.Persistence;

namespace Renmei.Application.Tests.Features.Learning;

public sealed class Sm2EngineServiceTests
{
    private sealed class MutableTimeProvider(DateTimeOffset initialUtcNow) : TimeProvider
    {
        public DateTimeOffset CurrentUtcNow { get; set; } = initialUtcNow;
        public override DateTimeOffset GetUtcNow() => CurrentUtcNow;
    }

    private sealed class ConfigurableCurrentUser(Guid? userId) : ICurrentUser
    {
        public Guid? UserId => userId;
        public string? IpAddress => "127.0.0.1";
    }

    private sealed class CapturingLogger<T> : ILogger<T>
    {
        public List<string> Messages { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
            => Messages.Add(formatter(state, exception));
    }

    private static readonly DateTimeOffset BaseTimeUtc = new(2026, 12, 10, 8, 0, 0, TimeSpan.Zero);

    private static async Task<(Guid UserId, int KanjiId)> SeedLearnerAndPublishedKanjiAsync(
        TestDb db,
        string email = "hocvien@renmei.vn",
        string timeZone = "Asia/Ho_Chi_Minh",
        string character = "日")
    {
        await using var ctx = db.NewContext();
        var user = new User(email, "hashed-pwd", "Minh Anh", timeZone, BaseTimeUtc.UtcDateTime);
        user.AddRole(RoleIds.User);

        var kanji = KanjiBuilder.Create(character, level: 5, status: KanjiStatus.Published, hanViet: "nhật");
        ctx.Users.Add(user);
        ctx.Kanji.Add(kanji);
        await ctx.SaveChangesAsync();

        return (user.Id, kanji.Id);
    }

    /// <summary>
    /// Kiểm chứng FR-003 AC-03: Mỗi lượt chấm điểm thành công ghi đúng 1 dòng bất biến vào ReviewLogs
    /// với đầy đủ Rating, PrevInterval/NewInterval, PrevEase/NewEase, TimeTakenMs, ClientEventId, ReviewedAt;
    /// gửi lặp lại cùng ClientEventId không sinh thêm dòng nào và không ghi lộ PII ra log.
    /// </summary>
    [Fact]
    [Trait("Requirement", "FR-003")]
    [Trait("Requirement", "NFR-003")]
    public async Task AC03_SubmitReviewAsync_writes_exact_single_ReviewLog_row_with_all_SM2_metrics_and_deduplicates_retries()
    {
        var db = new TestDb();
        var (userId, kanjiId) = await SeedLearnerAndPublishedKanjiAsync(db);
        var clock = new MutableTimeProvider(BaseTimeUtc);
        var logger = new CapturingLogger<Sm2EngineService>();
        var eventId = Guid.NewGuid();

        await using (var ctx1 = db.NewContext())
        {
            var sut = new Sm2EngineService(ctx1, new ConfigurableCurrentUser(userId), logger, clock);
            var first = await sut.SubmitReviewAsync(
                new ReviewRequest(eventId, kanjiId, ReviewQuality.ButtonEasy, TimeTakenMs: 1480),
                CancellationToken.None);

            Assert.True(first.IsSuccess);
            Assert.NotNull(first.Value);
            Assert.False(first.Value.Duplicate);
            Assert.Equal(kanjiId, first.Value.KanjiId);
            Assert.Equal(KanjiProgressState.Learning, first.Value.State);
            Assert.Equal(1, first.Value.IntervalDays);
            Assert.Equal(2.60, first.Value.EaseFactor);
            Assert.Equal(new DateOnly(2026, 12, 11), first.Value.NextReviewDate);
        }

        // Gửi lại cùng ClientEventId lần 2 và lần 3 (kể cả khi mạng retry với tham số khác): phải trả Duplicate = true, giữ đúng 1 dòng ReviewLogs
        clock.CurrentUtcNow = BaseTimeUtc.AddMinutes(5);
        await using (var ctx2 = db.NewContext())
        {
            var sut = new Sm2EngineService(ctx2, new ConfigurableCurrentUser(userId), logger, clock);
            var retry = await sut.SubmitReviewAsync(
                new ReviewRequest(eventId, kanjiId, ReviewQuality.ButtonEasy, TimeTakenMs: 1480),
                CancellationToken.None);

            Assert.True(retry.IsSuccess);
            Assert.True(retry.Value!.Duplicate);
            Assert.Equal(1, retry.Value.IntervalDays);
            Assert.Equal(2.60, retry.Value.EaseFactor);
            Assert.Equal(new DateOnly(2026, 12, 11), retry.Value.NextReviewDate);
        }

        await using var verify = db.NewContext();
        var savedLog = await verify.ReviewLogs.AsNoTracking().SingleAsync();
        Assert.Equal(userId, savedLog.UserId);
        Assert.Equal(kanjiId, savedLog.KanjiId);
        Assert.Equal(eventId, savedLog.ClientEventId);
        Assert.Equal(ReviewQuality.ButtonEasy, savedLog.Rating);
        Assert.Equal(2.50, savedLog.PrevEase);
        Assert.Equal(2.60, savedLog.NewEase);
        Assert.Equal(0, savedLog.PrevInterval);
        Assert.Equal(1, savedLog.NewInterval);
        Assert.Equal(1480, savedLog.TimeTakenMs);
        Assert.Equal(BaseTimeUtc.UtcDateTime, savedLog.ReviewedAt);

        var progress = await verify.UserKanjiProgress.AsNoTracking().SingleAsync();
        Assert.Equal(1, progress.Repetitions);
        Assert.Equal(1, progress.IntervalDays);
        Assert.Equal(2.60, progress.EaseFactor);

        // Log hệ thống tuyệt đối không lộ email người học
        Assert.All(logger.Messages, m => Assert.DoesNotContain("hocvien@renmei.vn", m, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Kiểm chứng FR-003 AC-03 với TimeTakenMs = null (hợp lệ theo schema CSDL CK_ReviewLogs_TimeTakenMs).
    /// </summary>
    [Fact]
    [Trait("Requirement", "FR-003")]
    public async Task AC03_SubmitReviewAsync_persists_null_TimeTakenMs_cleanly_in_single_ReviewLog_row()
    {
        var db = new TestDb();
        var (userId, kanjiId) = await SeedLearnerAndPublishedKanjiAsync(db);
        var clock = new MutableTimeProvider(BaseTimeUtc);

        await using (var ctx = db.NewContext())
        {
            var sut = new Sm2EngineService(ctx, new ConfigurableCurrentUser(userId), new CapturingLogger<Sm2EngineService>(), clock);
            var res = await sut.SubmitReviewAsync(
                new ReviewRequest(Guid.NewGuid(), kanjiId, ReviewQuality.ButtonGood, TimeTakenMs: null),
                CancellationToken.None);

            Assert.True(res.IsSuccess);
        }

        await using var verify = db.NewContext();
        var log = await verify.ReviewLogs.AsNoTracking().SingleAsync();
        Assert.Null(log.TimeTakenMs);
        Assert.Equal(ReviewQuality.ButtonGood, log.Rating);
    }

    /// <summary>
    /// Kiểm chứng FR-003 AC-04 xuyên tầng Application -> Persistence -> KanjiQueryService:
    /// Thẻ chỉ được gắn Mastered khi đạt đồng thời chuỗi Nhớ liên tục &gt;= 3 VÀ IntervalDays &gt;= 21 ngày,
    /// đồng thời bị hạ ngay về Learning khi bấm Quên và cập nhật RemainingReview chính xác.
    /// </summary>
    [Fact]
    [Trait("Requirement", "FR-003")]
    [Trait("Requirement", "FR-005")]
    public async Task AC04_SubmitReviewAsync_promotes_to_Mastered_only_when_Repetitions_at_least_3_and_Interval_at_least_21_and_syncs_KanjiDetail()
    {
        var db = new TestDb();
        var (userId, kanjiId) = await SeedLearnerAndPublishedKanjiAsync(db);
        var currentUser = new ConfigurableCurrentUser(userId);
        var clock = new MutableTimeProvider(BaseTimeUtc);

        // Lượt 1 (ngày 10/12): Repetitions = 1, Interval = 1 -> Learning
        await using (var ctx = db.NewContext())
        {
            var sut = new Sm2EngineService(ctx, currentUser, new CapturingLogger<Sm2EngineService>(), clock);
            var r1 = await sut.SubmitReviewAsync(new ReviewRequest(Guid.NewGuid(), kanjiId, ReviewQuality.ButtonGood, 900), CancellationToken.None);
            Assert.Equal(KanjiProgressState.Learning, r1.Value!.State);
            Assert.Equal(1, r1.Value.IntervalDays);
            Assert.Equal(0, r1.Value.RemainingReview);
        }

        // Lượt 2 (ngày 11/12): Repetitions = 2, Interval = 6 -> Review
        clock.CurrentUtcNow = BaseTimeUtc.AddDays(1);
        await using (var ctx = db.NewContext())
        {
            var sut = new Sm2EngineService(ctx, currentUser, new CapturingLogger<Sm2EngineService>(), clock);
            var r2 = await sut.SubmitReviewAsync(new ReviewRequest(Guid.NewGuid(), kanjiId, ReviewQuality.ButtonGood, 850), CancellationToken.None);
            Assert.Equal(KanjiProgressState.Review, r2.Value!.State);
            Assert.Equal(6, r2.Value.IntervalDays);
        }

        // Lượt 3 (ngày 17/12): Repetitions = 3 (>= 3) nhưng Interval = 15 (< 21) -> VẪN PHẢI Ở REVIEW!
        clock.CurrentUtcNow = BaseTimeUtc.AddDays(7);
        await using (var ctx = db.NewContext())
        {
            var sut = new Sm2EngineService(ctx, currentUser, new CapturingLogger<Sm2EngineService>(), clock);
            var r3 = await sut.SubmitReviewAsync(new ReviewRequest(Guid.NewGuid(), kanjiId, ReviewQuality.ButtonGood, 800), CancellationToken.None);
            Assert.Equal(KanjiProgressState.Review, r3.Value!.State);
            Assert.Equal(15, r3.Value.IntervalDays);
        }

        // Lượt 4 (ngày 01/01/2027): Repetitions = 4 (>= 3) VÀ Interval = round(15 * 2.5) = 38 (>= 21) -> LÊN MASTERED!
        clock.CurrentUtcNow = BaseTimeUtc.AddDays(22);
        await using (var ctx = db.NewContext())
        {
            var sut = new Sm2EngineService(ctx, currentUser, new CapturingLogger<Sm2EngineService>(), clock);
            var r4 = await sut.SubmitReviewAsync(new ReviewRequest(Guid.NewGuid(), kanjiId, ReviewQuality.ButtonGood, 750), CancellationToken.None);
            Assert.Equal(KanjiProgressState.Mastered, r4.Value!.State);
            Assert.Equal(38, r4.Value.IntervalDays);
            Assert.Equal(new DateOnly(2027, 2, 8), r4.Value.NextReviewDate);

            // KanjiQueryService.GetAsync trả về đúng trạng thái Mastered của học viên
            var querySvc = new KanjiQueryService(ctx, currentUser);
            var detail = await querySvc.GetAsync(kanjiId, CancellationToken.None);
            Assert.NotNull(detail);
            Assert.Equal(KanjiProgressState.Mastered, detail.State);
        }

        // Bấm Quên (1) trên thẻ Mastered -> hạ ngay xuống Learning, DueDate hôm nay -> RemainingReview = 1
        clock.CurrentUtcNow = BaseTimeUtc.AddDays(60);
        await using (var ctx = db.NewContext())
        {
            var sut = new Sm2EngineService(ctx, currentUser, new CapturingLogger<Sm2EngineService>(), clock);
            var lapse = await sut.SubmitReviewAsync(new ReviewRequest(Guid.NewGuid(), kanjiId, ReviewQuality.ButtonForgot, 2200), CancellationToken.None);
            Assert.Equal(KanjiProgressState.Learning, lapse.Value!.State);
            Assert.Equal(1, lapse.Value.IntervalDays);
            Assert.Equal(1.96, lapse.Value.EaseFactor);
            Assert.Equal(1, lapse.Value.RemainingReview);
        }

        await using var verify = db.NewContext();
        Assert.Equal(5, await verify.ReviewLogs.CountAsync());
    }

    /// <summary>
    /// Kiểm chứng FR-003 AC-05 kết hợp AC-04 &amp; AC-03:
    /// Bài ôn bị trễ N = 5 ngày nhưng học viên vẫn bấm Nhớ (rating &gt;= 3) được tính Interval mới theo
    /// round((Interval cũ + N) * EaseFactor) = round((6 + 5) * 2.5) = 28 (&gt;= 21 -&gt; lên thẳng Mastered ở lượt 3),
    /// đồng thời chặn client gửi ReviewedAt tương lai để gian lận số ngày trễ N.
    /// </summary>
    [Fact]
    [Trait("Requirement", "FR-003")]
    public async Task AC05_Overdue_recall_persists_late_adjusted_interval_and_clamps_future_client_timestamps()
    {
        var db = new TestDb();
        var (userId, kanjiId) = await SeedLearnerAndPublishedKanjiAsync(db);
        var currentUser = new ConfigurableCurrentUser(userId);
        var clock = new MutableTimeProvider(BaseTimeUtc);

        // Đưa thẻ tới trạng thái Review: Interval cũ = 6 ngày, DueDate = 17/12/2026
        await using (var ctx = db.NewContext())
        {
            var sut = new Sm2EngineService(ctx, currentUser, new CapturingLogger<Sm2EngineService>(), clock);
            await sut.SubmitReviewAsync(new ReviewRequest(Guid.NewGuid(), kanjiId, ReviewQuality.ButtonGood, 900), CancellationToken.None);

            clock.CurrentUtcNow = BaseTimeUtc.AddDays(1);
            var second = await sut.SubmitReviewAsync(new ReviewRequest(Guid.NewGuid(), kanjiId, ReviewQuality.ButtonGood, 850), CancellationToken.None);
            Assert.Equal(new DateOnly(2026, 12, 17), second.Value!.NextReviewDate);
        }

        // Học viên mở ra ôn trễ N = 5 ngày vào ngày 22/12/2026, thậm chí thiết bị gửi ReviewedAt vống tới năm 2027:
        // Hệ thống kẹp ReviewedAt về đúng giờ Server (22/12/2026) -> N = 5 -> Interval = round((6 + 5) * 2.5) = 28 ngày -> Mastered!
        clock.CurrentUtcNow = new DateTimeOffset(2026, 12, 22, 9, 30, 0, TimeSpan.Zero);
        var spoofedFutureClientTime = clock.CurrentUtcNow.AddDays(30);

        await using (var ctx = db.NewContext())
        {
            var sut = new Sm2EngineService(ctx, currentUser, new CapturingLogger<Sm2EngineService>(), clock);
            var overdueRes = await sut.SubmitReviewAsync(
                new ReviewRequest(Guid.NewGuid(), kanjiId, ReviewQuality.ButtonGood, TimeTakenMs: 1320, ReviewedAt: spoofedFutureClientTime),
                CancellationToken.None);

            Assert.True(overdueRes.IsSuccess);
            Assert.Equal(28, overdueRes.Value!.IntervalDays);
            Assert.Equal(KanjiProgressState.Mastered, overdueRes.Value.State);
            Assert.Equal(new DateOnly(2027, 1, 19), overdueRes.Value.NextReviewDate);
        }

        await using var verify = db.NewContext();
        var logs = await verify.ReviewLogs.AsNoTracking().OrderBy(r => r.Id).ToListAsync();
        Assert.Equal(3, logs.Count);

        var overdueLog = logs[2];
        Assert.Equal(6, overdueLog.PrevInterval);
        Assert.Equal(28, overdueLog.NewInterval);
        Assert.Equal(2.5, overdueLog.PrevEase);
        Assert.Equal(2.5, overdueLog.NewEase);
        Assert.Equal(1320, overdueLog.TimeTakenMs);
        Assert.Equal(clock.CurrentUtcNow.UtcDateTime, overdueLog.ReviewedAt);
    }

    /// <summary>
    /// Kiểm chứng SubmitBatchAsync cho luồng đồng bộ offline (NFR-003.2, FR-003 AC-02 &amp; AC-03):
    /// Xử lý tuần tự Quên rồi Nhớ lại cùng một chữ trong ngày, khử trùng lặp ngay trong cùng 1 batch lẫn đã lưu trước đó,
    /// bảo toàn ngày học thực tế theo múi giờ người học khi đồng bộ muộn sang ngày hôm sau.
    /// </summary>
    [Fact]
    [Trait("Requirement", "FR-003")]
    [Trait("Requirement", "NFR-003")]
    public async Task SubmitBatchAsync_processes_same_kanji_lapse_and_recovery_deduplicates_within_batch_and_preserves_offline_study_dates()
    {
        var db = new TestDb();
        Guid userId;
        int kanji1Id;
        int kanji2Id;

        await using (var seed = db.NewContext())
        {
            var user = new User("offline@renmei.vn", "hash", "Học Offline", "Asia/Ho_Chi_Minh", BaseTimeUtc.UtcDateTime);
            user.AddRole(RoleIds.User);
            var k1 = KanjiBuilder.Create("月", level: 5, status: KanjiStatus.Published, hanViet: "nguyệt");
            var k2 = KanjiBuilder.Create("火", level: 5, status: KanjiStatus.Published, hanViet: "hỏa");
            seed.Users.Add(user);
            seed.Kanji.AddRange(k1, k2);
            await seed.SaveChangesAsync();

            userId = user.Id;
            kanji1Id = k1.Id;
            kanji2Id = k2.Id;
        }

        // Giả lập học viên học offline tối 08/12/2026 (giờ Việt Nam), tới ngày 10/12/2026 mới có mạng đồng bộ
        var offlineT1 = new DateTimeOffset(2026, 12, 8, 13, 0, 0, TimeSpan.Zero); // 20:00 08/12 UTC+7
        var offlineT2 = new DateTimeOffset(2026, 12, 8, 13, 10, 0, TimeSpan.Zero); // 20:10 08/12 UTC+7
        var offlineT3 = new DateTimeOffset(2026, 12, 8, 16, 59, 59, TimeSpan.Zero); // 23:59:59 08/12 UTC+7

        var ev1 = Guid.NewGuid();
        var ev2 = Guid.NewGuid();
        var ev3 = Guid.NewGuid();

        var syncClock = new MutableTimeProvider(BaseTimeUtc); // Server đang ở ngày 10/12/2026
        await using (var ctx = db.NewContext())
        {
            var sut = new Sm2EngineService(ctx, new ConfigurableCurrentUser(userId), new CapturingLogger<Sm2EngineService>(), syncClock);
            var batchRes = await sut.SubmitBatchAsync(
                new ReviewBatchRequest(
                [
                    new ReviewRequest(ev1, kanji1Id, ReviewQuality.ButtonForgot, 2000, offlineT1),
                    new ReviewRequest(ev2, kanji1Id, ReviewQuality.ButtonGood, 950, offlineT2),
                    new ReviewRequest(ev3, kanji2Id, ReviewQuality.ButtonEasy, 600, offlineT3),
                    new ReviewRequest(ev3, kanji2Id, ReviewQuality.ButtonEasy, 600, offlineT3) // Trùng ngay trong cùng batch!
                ]),
                CancellationToken.None);

            Assert.True(batchRes.IsSuccess);
            var results = batchRes.Value!.Results;
            Assert.Equal(4, results.Count);

            Assert.False(results[0].Duplicate);
            Assert.Equal(KanjiProgressState.Learning, results[0].State);
            Assert.Equal(new DateOnly(2026, 12, 8), results[0].NextReviewDate);

            Assert.False(results[1].Duplicate);
            Assert.Equal(KanjiProgressState.Learning, results[1].State);
            Assert.Equal(1.96, results[1].EaseFactor);
            Assert.Equal(new DateOnly(2026, 12, 9), results[1].NextReviewDate);

            Assert.False(results[2].Duplicate);
            Assert.Equal(2.60, results[2].EaseFactor);
            Assert.Equal(new DateOnly(2026, 12, 9), results[2].NextReviewDate);

            // Phần tử thứ 4 trùng ClientEventId ev3 ngay trong batch -> đánh dấu Duplicate = true, không nhân đôi
            Assert.True(results[3].Duplicate);
            Assert.Equal(2.60, results[3].EaseFactor);

            // Vì ngày đồng bộ hiện tại là 10/12/2026 mà cả 2 chữ đều có DueDate = 09/12/2026 (<= 10/12), RemainingReview = 2
            Assert.Equal(2, results[3].RemainingReview);
        }

        await using var verify = db.NewContext();
        Assert.Equal(3, await verify.ReviewLogs.CountAsync());
        Assert.Equal(2, await verify.UserKanjiProgress.CountAsync());
    }

    private sealed class ConcurrentClientEventRaceInterceptor(
        Func<ApplicationDbContext> createSeparateContext,
        Guid userId,
        int kanjiId,
        Guid clientEventId,
        DateTime reviewedAtUtc) : SaveChangesInterceptor
    {
        private int _triggered;

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            if (Interlocked.Exchange(ref _triggered, 1) == 0)
            {
                await using var winnerCtx = createSeparateContext();
                var winnerProgress = new UserKanjiProgress(userId, kanjiId);
                var studyDate = StudyDateResolver.ResolveStudyDate(reviewedAtUtc, "Asia/Ho_Chi_Minh");
                var winnerLog = winnerProgress.RecordReview(clientEventId, ReviewQuality.ButtonGood, 900, studyDate, reviewedAtUtc);
                winnerCtx.UserKanjiProgress.Add(winnerProgress);
                winnerCtx.ReviewLogs.Add(winnerLog);
                await winnerCtx.SaveChangesAsync(cancellationToken);

                throw new DbUpdateException(
                    "Simulated concurrent ClientEventId insert race.",
                    new InvalidOperationException("Cannot insert duplicate key row in object 'dbo.ReviewLogs' with unique index 'IX_ReviewLogs_ClientEventId' (Error 2601)."));
            }

            return await base.SavingChangesAsync(eventData, result, cancellationToken);
        }
    }

    /// <summary>
    /// Kiểm chứng đua song song (race condition) khi hai request có cùng ClientEventId vượt qua bước đọc kiểm tra ban đầu:
    /// Request thua cuộc bắt DbUpdateException (Error 2601 / UNIQUE), dọn sạch ChangeTracker và trả về kết quả đã lưu
    /// với Duplicate = true, đảm bảo trong CSDL chỉ tồn tại đúng 1 dòng ReviewLogs.
    /// </summary>
    [Fact]
    [Trait("Requirement", "FR-003")]
    [Trait("Requirement", "NFR-003")]
    public async Task SubmitReviewAsync_recovers_gracefully_from_concurrent_unique_index_race_and_keeps_single_ReviewLog()
    {
        var dbName = $"sm2-race-{Guid.NewGuid()}";
        var plainOptions = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(dbName)
            .Options;

        Guid userId;
        int kanjiId;
        await using (var seed = new ApplicationDbContext(plainOptions))
        {
            var user = new User("race@renmei.vn", "hash", null, "Asia/Ho_Chi_Minh", BaseTimeUtc.UtcDateTime);
            user.AddRole(RoleIds.User);
            var kanji = KanjiBuilder.Create("水", level: 5, status: KanjiStatus.Published, hanViet: "thủy");
            seed.Users.Add(user);
            seed.Kanji.Add(kanji);
            await seed.SaveChangesAsync();
            userId = user.Id;
            kanjiId = kanji.Id;
        }

        var sharedEventId = Guid.NewGuid();
        var interceptor = new ConcurrentClientEventRaceInterceptor(
            () => new ApplicationDbContext(plainOptions),
            userId,
            kanjiId,
            sharedEventId,
            BaseTimeUtc.UtcDateTime);

        var raceOptions = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(dbName)
            .AddInterceptors(interceptor)
            .Options;

        await using (var losingCtx = new ApplicationDbContext(raceOptions))
        {
            var sut = new Sm2EngineService(
                losingCtx,
                new ConfigurableCurrentUser(userId),
                new CapturingLogger<Sm2EngineService>(),
                new MutableTimeProvider(BaseTimeUtc));

            var res = await sut.SubmitReviewAsync(
                new ReviewRequest(sharedEventId, kanjiId, ReviewQuality.ButtonGood, 900),
                CancellationToken.None);

            Assert.True(res.IsSuccess);
            Assert.True(res.Value!.Duplicate);
            Assert.Equal(1, res.Value.IntervalDays);
            Assert.Equal(2.50, res.Value.EaseFactor);
        }

        await using var verify = new ApplicationDbContext(plainOptions);
        Assert.Equal(1, await verify.ReviewLogs.CountAsync());
        Assert.Equal(1, await verify.UserKanjiProgress.CountAsync());
    }

    /// <summary>
    /// Kiểm chứng xung đột ClientEventId khác ngữ cảnh (dùng lại ClientEventId cho chữ Kanji khác hoặc người dùng khác,
    /// hoặc dùng chung 1 ClientEventId cho 2 chữ Kanji khác nhau trong cùng một batch) đều bị từ chối với ClientEventConflict.
    /// </summary>
    [Fact]
    [Trait("Requirement", "FR-003")]
    [Trait("Requirement", "NFR-003")]
    public async Task SubmitReview_and_Batch_reject_ClientEventId_reused_across_different_users_or_kanji_without_mutating_state()
    {
        var db = new TestDb();
        Guid userAId;
        Guid userBId;
        int kanji1Id;
        int kanji2Id;

        await using (var seed = db.NewContext())
        {
            var userA = new User("a@renmei.vn", "hash", null, "UTC", BaseTimeUtc.UtcDateTime);
            var userB = new User("b@renmei.vn", "hash", null, "UTC", BaseTimeUtc.UtcDateTime);
            var k1 = KanjiBuilder.Create("木", level: 5, status: KanjiStatus.Published, hanViet: "mộc");
            var k2 = KanjiBuilder.Create("金", level: 5, status: KanjiStatus.Published, hanViet: "kim");
            seed.Users.AddRange(userA, userB);
            seed.Kanji.AddRange(k1, k2);
            await seed.SaveChangesAsync();

            userAId = userA.Id;
            userBId = userB.Id;
            kanji1Id = k1.Id;
            kanji2Id = k2.Id;
        }

        var eventA = Guid.NewGuid();
        var clock = new MutableTimeProvider(BaseTimeUtc);

        await using (var ctx = db.NewContext())
        {
            var sutA = new Sm2EngineService(ctx, new ConfigurableCurrentUser(userAId), new CapturingLogger<Sm2EngineService>(), clock);
            Assert.True((await sutA.SubmitReviewAsync(new ReviewRequest(eventA, kanji1Id, 4, 800), CancellationToken.None)).IsSuccess);

            // Cùng User A nhưng gửi lại eventA cho chữ Kanji khác (kanji2Id) -> ClientEventConflict
            var wrongKanji = await sutA.SubmitReviewAsync(new ReviewRequest(eventA, kanji2Id, 4, 800), CancellationToken.None);
            Assert.Equal(LearningError.ClientEventConflict, wrongKanji.Error);

            // User B gửi trùng eventA của User A -> ClientEventConflict
            var sutB = new Sm2EngineService(ctx, new ConfigurableCurrentUser(userBId), new CapturingLogger<Sm2EngineService>(), clock);
            var wrongUser = await sutB.SubmitReviewAsync(new ReviewRequest(eventA, kanji1Id, 4, 800), CancellationToken.None);
            Assert.Equal(LearningError.ClientEventConflict, wrongUser.Error);

            // Trong cùng một Batch, hai mục khác KanjiId dùng chung một ClientEventId mới -> ClientEventConflict và không lưu mục nào
            var intraBatchSharedId = Guid.NewGuid();
            var conflictBatch = await sutB.SubmitBatchAsync(
                new ReviewBatchRequest(
                [
                    new ReviewRequest(intraBatchSharedId, kanji1Id, 4, 700),
                    new ReviewRequest(intraBatchSharedId, kanji2Id, 5, 700)
                ]),
                CancellationToken.None);
            Assert.Equal(LearningError.ClientEventConflict, conflictBatch.Error);
        }

        await using var verify = db.NewContext();
        Assert.Equal(1, await verify.ReviewLogs.CountAsync());
        Assert.Equal(0, await verify.UserKanjiProgress.CountAsync(p => p.UserId == userBId));
    }

    /// <summary>
    /// Kiểm chứng các nhánh bảo vệ bảo mật, trạng thái xuất bản Kanji và dữ liệu đầu vào không hợp lệ:
    /// Không bao giờ ghi dòng rác vào ReviewLogs hoặc UserKanjiProgress khi thao tác thất bại.
    /// </summary>
    [Fact]
    [Trait("Requirement", "FR-003")]
    [Trait("Requirement", "NFR-002")]
    public async Task SubmitReview_and_Batch_enforce_active_authenticated_user_Published_kanji_and_valid_payloads()
    {
        var db = new TestDb();
        Guid activeUserId;
        Guid lockedUserId;
        int publishedKanjiId;
        int draftKanjiId;

        await using (var seed = db.NewContext())
        {
            var active = new User("active@renmei.vn", "hash", null, "UTC", BaseTimeUtc.UtcDateTime);
            var admin = new User("admin@renmei.vn", "hash", null, "UTC", BaseTimeUtc.UtcDateTime);
            admin.AddRole(RoleIds.Admin);
            var locked = new User("locked@renmei.vn", "hash", null, "UTC", BaseTimeUtc.UtcDateTime);
            locked.UpdateStatusByAdmin(UserStatus.Locked, admin.Id);

            var pubKanji = KanjiBuilder.Create("土", level: 5, status: KanjiStatus.Published, hanViet: "thổ");
            var draftKanji = KanjiBuilder.Create("山", level: 5, status: KanjiStatus.Draft, hanViet: "sơn");

            seed.Users.AddRange(active, admin, locked);
            seed.Kanji.AddRange(pubKanji, draftKanji);
            await seed.SaveChangesAsync();

            activeUserId = active.Id;
            lockedUserId = locked.Id;
            publishedKanjiId = pubKanji.Id;
            draftKanjiId = draftKanji.Id;
        }

        var clock = new MutableTimeProvider(BaseTimeUtc);
        await using (var ctx = db.NewContext())
        {
            var unauthSut = new Sm2EngineService(ctx, new ConfigurableCurrentUser(null), new CapturingLogger<Sm2EngineService>(), clock);
            await Assert.ThrowsAsync<ArgumentNullException>(() => unauthSut.SubmitReviewAsync(null!, CancellationToken.None));
            await Assert.ThrowsAsync<ArgumentNullException>(() => unauthSut.SubmitBatchAsync(null!, CancellationToken.None));

            Assert.Equal(
                LearningError.Unauthorized,
                (await unauthSut.SubmitReviewAsync(new ReviewRequest(Guid.NewGuid(), publishedKanjiId, 4), CancellationToken.None)).Error);

            var lockedSut = new Sm2EngineService(ctx, new ConfigurableCurrentUser(lockedUserId), new CapturingLogger<Sm2EngineService>(), clock);
            Assert.Equal(
                LearningError.Unauthorized,
                (await lockedSut.SubmitReviewAsync(new ReviewRequest(Guid.NewGuid(), publishedKanjiId, 4), CancellationToken.None)).Error);

            var activeSut = new Sm2EngineService(ctx, new ConfigurableCurrentUser(activeUserId), new CapturingLogger<Sm2EngineService>(), clock);

            // Đầu vào không hợp lệ -> InvalidInput
            Assert.Equal(
                LearningError.InvalidInput,
                (await activeSut.SubmitReviewAsync(new ReviewRequest(Guid.Empty, publishedKanjiId, 4), CancellationToken.None)).Error);
            Assert.Equal(
                LearningError.InvalidInput,
                (await activeSut.SubmitReviewAsync(new ReviewRequest(Guid.NewGuid(), publishedKanjiId, 9), CancellationToken.None)).Error);
            Assert.Equal(
                LearningError.InvalidInput,
                (await activeSut.SubmitBatchAsync(new ReviewBatchRequest([]), CancellationToken.None)).Error);

            // Kanji ở trạng thái Draft hoặc không tồn tại -> KanjiNotFound (kể cả khi nằm lẫn trong Batch cũng không lưu một phần)
            Assert.Equal(
                LearningError.KanjiNotFound,
                (await activeSut.SubmitReviewAsync(new ReviewRequest(Guid.NewGuid(), draftKanjiId, 4), CancellationToken.None)).Error);
            Assert.Equal(
                LearningError.KanjiNotFound,
                (await activeSut.SubmitBatchAsync(
                    new ReviewBatchRequest(
                    [
                        new ReviewRequest(Guid.NewGuid(), publishedKanjiId, 4),
                        new ReviewRequest(Guid.NewGuid(), 999_999, 4)
                    ]),
                    CancellationToken.None)).Error);
        }

        await using var verify = db.NewContext();
        Assert.Equal(0, await verify.ReviewLogs.CountAsync());
        Assert.Equal(0, await verify.UserKanjiProgress.CountAsync());
    }
}
