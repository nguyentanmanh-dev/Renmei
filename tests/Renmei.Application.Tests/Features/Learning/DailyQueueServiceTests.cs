using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Renmei.Application.Abstractions;
using Renmei.Application.Features.Learning;
using Renmei.Application.Tests.Support;
using Renmei.Domain.Enums;
using Renmei.Domain.Learning;
using Renmei.Domain.Users;

namespace Renmei.Application.Tests.Features.Learning;

public sealed class DailyQueueServiceTests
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

    private static readonly DateTimeOffset BaseTimeUtc = new(2026, 12, 12, 8, 0, 0, TimeSpan.Zero);

    /// <summary>
    /// Người học mới (CurrentLevel = null) mặc định mở khóa chữ Kanji N5 (level = 5) theo DailyNewCardGoal,
    /// bỏ qua chữ Draft/Archived và không mở khóa chữ N4..N1; gọi lặp lại cùng ngày giữ nguyên số thẻ (idempotent).
    /// </summary>
    [Fact]
    [Trait("Requirement", "FR-004")]
    [Trait("Requirement", "FR-005")]
    [Trait("Requirement", "NFR-005")]
    public async Task StartLearningNewKanjiAsync_defaults_null_CurrentLevel_to_N5_respects_DailyNewCardGoal_and_is_idempotent()
    {
        var db = new TestDb();
        Guid userId;
        int n5A, n5B, n5C, n5D, n5Draft, n4Pub;

        await using (var seed = db.NewContext())
        {
            var learner = new User("starter@renmei.vn", "hash", "Người Mới", "Asia/Ho_Chi_Minh", BaseTimeUtc.UtcDateTime, dailyNewCardGoal: 3);
            learner.AddRole(RoleIds.User);

            var k1 = KanjiBuilder.Create("一", level: 5, status: KanjiStatus.Published, hanViet: "nhất");
            var k2 = KanjiBuilder.Create("二", level: 5, status: KanjiStatus.Published, hanViet: "nhị");
            var k3 = KanjiBuilder.Create("三", level: 5, status: KanjiStatus.Published, hanViet: "tam");
            var k4 = KanjiBuilder.Create("四", level: 5, status: KanjiStatus.Published, hanViet: "tứ");
            var kDraft = KanjiBuilder.Create("五", level: 5, status: KanjiStatus.Draft, hanViet: "ngũ");
            var kN4 = KanjiBuilder.Create("会", level: 4, status: KanjiStatus.Published, hanViet: "hội");

            seed.Users.Add(learner);
            seed.Kanji.AddRange(k1, k2, k3, k4, kDraft, kN4);
            await seed.SaveChangesAsync();

            userId = learner.Id;
            n5A = k1.Id;
            n5B = k2.Id;
            n5C = k3.Id;
            n5D = k4.Id;
            n5Draft = kDraft.Id;
            n4Pub = kN4.Id;
        }

        var clock = new MutableTimeProvider(BaseTimeUtc);
        var logger = new CapturingLogger<DailyQueueService>();

        await using (var ctx1 = db.NewContext())
        {
            var sut = new DailyQueueService(ctx1, new ConfigurableCurrentUser(userId), logger, clock);
            var res = await sut.StartLearningNewKanjiAsync(new StartLearningRequest(), CancellationToken.None);

            Assert.True(res.IsSuccess);
            var queue = res.Value!;
            Assert.Equal(new DateOnly(2026, 12, 12), queue.Date);
            Assert.Equal(3, queue.DailyGoal);
            Assert.Equal(3, queue.NewCardsCount);
            Assert.Equal(0, queue.ReviewCardsCount);
            Assert.Equal(0, queue.CompletedToday);
            Assert.Equal([n5A, n5B, n5C], queue.Items.Select(i => i.KanjiId));
            Assert.All(queue.Items, item =>
            {
                Assert.Equal(QueueItemKind.New, item.Kind);
                Assert.Equal(KanjiProgressState.Learning, item.Kanji.State);
                Assert.Equal(5, item.Kanji.JlptLevel);
            });
            Assert.DoesNotContain(queue.Items, i => i.KanjiId == n5D || i.KanjiId == n5Draft || i.KanjiId == n4Pub);
        }

        // Gọi lại lần 2 ngay sau đó: không mở khóa thêm n5D vì đã đủ DailyNewCardGoal = 3
        await using (var ctx2 = db.NewContext())
        {
            var sut = new DailyQueueService(ctx2, new ConfigurableCurrentUser(userId), logger, clock);
            var second = await sut.StartLearningNewKanjiAsync(new StartLearningRequest([]), CancellationToken.None);

            Assert.True(second.IsSuccess);
            Assert.Equal(3, second.Value!.NewCardsCount);
            Assert.Equal([n5A, n5B, n5C], second.Value.Items.Select(i => i.KanjiId));
        }

        // Log tuyệt đối không lộ email người học
        Assert.All(logger.Messages, m => Assert.DoesNotContain("starter@renmei.vn", m, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Người học ở trình độ N3 (CurrentLevel = 3): tự động mở khóa ưu tiên chữ N3 trước,
    /// nếu N3 còn ít hơn DailyNewCardGoal thì bù sang các cấp độ dễ hơn đã mở (N4 -> N5),
    /// tuyệt đối không mở khóa cấp độ khó hơn đang bị khóa (N2, N1).
    /// </summary>
    [Fact]
    [Trait("Requirement", "FR-002")]
    [Trait("Requirement", "FR-004")]
    public async Task StartLearningNewKanjiAsync_for_N3_user_prioritizes_N3_falls_back_to_N4_N5_and_excludes_locked_N2_N1()
    {
        var db = new TestDb();
        Guid userId;
        int n5Id, n4Id, n3AId, n3BId, n2Id, n1Id;

        await using (var seed = db.NewContext())
        {
            var user = new User("n3learner@renmei.vn", "hash", "Học N3", "UTC", BaseTimeUtc.UtcDateTime, dailyNewCardGoal: 4);
            user.SetCurrentLevel(3);
            user.AddRole(RoleIds.User);

            var kN5 = KanjiBuilder.Create("日", level: 5, status: KanjiStatus.Published, hanViet: "nhật");
            var kN4 = KanjiBuilder.Create("社", level: 4, status: KanjiStatus.Published, hanViet: "xã");
            var kN3A = KanjiBuilder.Create("政", level: 3, status: KanjiStatus.Published, hanViet: "chính");
            var kN3B = KanjiBuilder.Create("経", level: 3, status: KanjiStatus.Published, hanViet: "kinh");
            var kN2 = KanjiBuilder.Create("憲", level: 2, status: KanjiStatus.Published, hanViet: "hiến");
            var kN1 = KanjiBuilder.Create("鬱", level: 1, status: KanjiStatus.Published, hanViet: "uất");

            seed.Users.Add(user);
            seed.Kanji.AddRange(kN5, kN4, kN3A, kN3B, kN2, kN1);
            await seed.SaveChangesAsync();

            userId = user.Id;
            n5Id = kN5.Id;
            n4Id = kN4.Id;
            n3AId = kN3A.Id;
            n3BId = kN3B.Id;
            n2Id = kN2.Id;
            n1Id = kN1.Id;
        }

        await using var ctx = db.NewContext();
        var sut = new DailyQueueService(ctx, new ConfigurableCurrentUser(userId), new CapturingLogger<DailyQueueService>(), new MutableTimeProvider(BaseTimeUtc));
        var res = await sut.StartLearningNewKanjiAsync(new StartLearningRequest(), CancellationToken.None);

        Assert.True(res.IsSuccess);
        var queue = res.Value!;
        Assert.Equal(4, queue.NewCardsCount);

        // Thứ tự mở khóa: 2 chữ N3 trước -> N5 (5) -> N4 (4) hoặc các cấp dễ hơn đã mở; N2 và N1 bị khóa hoàn toàn
        Assert.Equal(n3AId, queue.Items[0].KanjiId);
        Assert.Equal(n3BId, queue.Items[1].KanjiId);
        Assert.Contains(queue.Items, i => i.KanjiId == n5Id);
        Assert.Contains(queue.Items, i => i.KanjiId == n4Id);
        Assert.DoesNotContain(queue.Items, i => i.KanjiId == n2Id || i.KanjiId == n1Id);
    }

    /// <summary>
    /// Chế độ chỉ định tường minh danh sách kanjiIds:
    /// Chặn mở khóa chữ vượt cấp độ của người dùng (KanjiLevelLocked), chặn vượt hạn mức ngày (DailyGoalExceeded),
    /// và cho phép gọi lặp idempotent các chữ đã mở khóa.
    /// </summary>
    [Fact]
    [Trait("Requirement", "FR-004")]
    public async Task StartLearningNewKanjiAsync_explicit_kanjiIds_enforces_level_lock_daily_quota_and_idempotency()
    {
        var db = new TestDb();
        Guid userId;
        int n5A, n5B, n5C, n4Locked;

        await using (var seed = db.NewContext())
        {
            var user = new User("explicit@renmei.vn", "hash", null, "UTC", BaseTimeUtc.UtcDateTime, dailyNewCardGoal: 2);
            user.SetCurrentLevel(5);
            user.AddRole(RoleIds.User);

            var k1 = KanjiBuilder.Create("上", level: 5, status: KanjiStatus.Published, hanViet: "thượng");
            var k2 = KanjiBuilder.Create("下", level: 5, status: KanjiStatus.Published, hanViet: "hạ");
            var k3 = KanjiBuilder.Create("中", level: 5, status: KanjiStatus.Published, hanViet: "trung");
            var k4 = KanjiBuilder.Create("験", level: 4, status: KanjiStatus.Published, hanViet: "nghiệm");

            seed.Users.Add(user);
            seed.Kanji.AddRange(k1, k2, k3, k4);
            await seed.SaveChangesAsync();

            userId = user.Id;
            n5A = k1.Id;
            n5B = k2.Id;
            n5C = k3.Id;
            n4Locked = k4.Id;
        }

        var clock = new MutableTimeProvider(BaseTimeUtc);
        await using var ctx = db.NewContext();
        var sut = new DailyQueueService(ctx, new ConfigurableCurrentUser(userId), new CapturingLogger<DailyQueueService>(), clock);

        // 1. Học viên N5 yêu cầu mở chữ N4 -> KanjiLevelLocked, không mở chữ nào
        var lockedRes = await sut.StartLearningNewKanjiAsync(new StartLearningRequest([n5A, n4Locked]), CancellationToken.None);
        Assert.Equal(LearningError.KanjiLevelLocked, lockedRes.Error);
        Assert.Equal(0, await ctx.UserKanjiProgress.CountAsync());

        // 2. Yêu cầu 3 chữ mới trong khi DailyNewCardGoal = 2 -> DailyGoalExceeded
        var overQuotaRes = await sut.StartLearningNewKanjiAsync(new StartLearningRequest([n5A, n5B, n5C]), CancellationToken.None);
        Assert.Equal(LearningError.DailyGoalExceeded, overQuotaRes.Error);
        Assert.Equal(0, await ctx.UserKanjiProgress.CountAsync());

        // 3. Yêu cầu đúng 2 chữ N5 (kèm phần tử trùng trong mảng) -> thành công
        var okRes = await sut.StartLearningNewKanjiAsync(new StartLearningRequest([n5A, n5B, n5A]), CancellationToken.None);
        Assert.True(okRes.IsSuccess);
        Assert.Equal([n5A, n5B], okRes.Value!.Items.Select(i => i.KanjiId));

        // 4. Gửi lặp lại chính 2 chữ đã mở khóa -> idempotent thành công (0 chữ mở mới thêm)
        var retryRes = await sut.StartLearningNewKanjiAsync(new StartLearningRequest([n5A, n5B]), CancellationToken.None);
        Assert.True(retryRes.IsSuccess);
        Assert.Equal(2, retryRes.Value!.NewCardsCount);
    }

    /// <summary>
    /// Kiểm chứng thứ tự hàng đợi chuẩn FR-004 AC-02 &amp; AC-03 (Overdue -> Review -> New)
    /// và sự phối hợp giữa DailyQueueService với Sm2EngineService trong cùng một phiên học.
    /// </summary>
    [Fact]
    [Trait("Requirement", "FR-003")]
    [Trait("Requirement", "FR-004")]
    public async Task DailyQueue_orders_Overdue_before_Review_before_New_and_updates_counts_after_SM2_reviews()
    {
        var db = new TestDb();
        Guid userId;
        int kOverdueId, kDueTodayId, kNew1Id, kNew2Id;

        var day0 = new DateOnly(2026, 12, 10);
        var today = new DateOnly(2026, 12, 12);

        await using (var seed = db.NewContext())
        {
            var user = new User("queue-order@renmei.vn", "hash", null, "UTC", BaseTimeUtc.UtcDateTime, dailyNewCardGoal: 2);
            user.AddRole(RoleIds.User);

            var kOverdue = KanjiBuilder.Create("水", level: 5, status: KanjiStatus.Published, hanViet: "thủy");
            var kDueToday = KanjiBuilder.Create("火", level: 5, status: KanjiStatus.Published, hanViet: "hỏa");
            var kNew1 = KanjiBuilder.Create("木", level: 5, status: KanjiStatus.Published, hanViet: "mộc");
            var kNew2 = KanjiBuilder.Create("金", level: 5, status: KanjiStatus.Published, hanViet: "kim");

            seed.Users.Add(user);
            seed.Kanji.AddRange(kOverdue, kDueToday, kNew1, kNew2);
            await seed.SaveChangesAsync();

            // Tạo 1 thẻ quá hạn (DueDate = 11/12 < 12/12) và 1 thẻ đúng hạn hôm nay (DueDate = 12/12)
            var overdueProgress = new UserKanjiProgress(user.Id, kOverdue.Id);
            var overdueLog = overdueProgress.RecordReview(Guid.NewGuid(), ReviewQuality.ButtonGood, 800, day0, new DateTime(2026, 12, 10, 8, 0, 0, DateTimeKind.Utc));

            var dueTodayProgress = new UserKanjiProgress(user.Id, kDueToday.Id);
            var dueTodayLog = dueTodayProgress.RecordReview(Guid.NewGuid(), ReviewQuality.ButtonGood, 800, new DateOnly(2026, 12, 11), new DateTime(2026, 12, 11, 8, 0, 0, DateTimeKind.Utc));

            seed.UserKanjiProgress.AddRange(overdueProgress, dueTodayProgress);
            seed.ReviewLogs.AddRange(overdueLog, dueTodayLog);
            await seed.SaveChangesAsync();

            userId = user.Id;
            kOverdueId = kOverdue.Id;
            kDueTodayId = kDueToday.Id;
            kNew1Id = kNew1.Id;
            kNew2Id = kNew2.Id;
        }

        var clock = new MutableTimeProvider(BaseTimeUtc);
        var currentUser = new ConfigurableCurrentUser(userId);

        await using (var ctx = db.NewContext())
        {
            var queueSvc = new DailyQueueService(ctx, currentUser, new CapturingLogger<DailyQueueService>(), clock);
            var sm2Svc = new Sm2EngineService(ctx, currentUser, new CapturingLogger<Sm2EngineService>(), clock);

            // 1. Mở khóa 2 chữ mới hôm nay -> Hàng đợi phải xếp: Overdue (kOverdueId) -> Review (kDueTodayId) -> New (kNew1Id, kNew2Id)
            var started = await queueSvc.StartLearningNewKanjiAsync(new StartLearningRequest(), CancellationToken.None);
            Assert.True(started.IsSuccess);
            Assert.Equal(today, started.Value!.Date);
            Assert.Equal(2, started.Value.ReviewCardsCount);
            Assert.Equal(2, started.Value.NewCardsCount);
            Assert.Equal([QueueItemKind.Overdue, QueueItemKind.Review, QueueItemKind.New, QueueItemKind.New], started.Value.Items.Select(i => i.Kind));
            Assert.Equal([kOverdueId, kDueTodayId, kNew1Id, kNew2Id], started.Value.Items.Select(i => i.KanjiId));

            // 2. Học viên chấm Nhớ (4) cho kNew1Id và chấm Quên (1) cho kNew2Id:
            // - kNew1Id rời hàng đợi hôm nay (lùi sang ngày mai)
            // - kNew2Id chuyển từ New sang Overdue (chữ quên trong ngày đứng nhóm đầu tiên!)
            // - CompletedToday tăng lên 2
            Assert.True((await sm2Svc.SubmitReviewAsync(new ReviewRequest(Guid.NewGuid(), kNew1Id, ReviewQuality.ButtonGood, 900), CancellationToken.None)).IsSuccess);
            Assert.True((await sm2Svc.SubmitReviewAsync(new ReviewRequest(Guid.NewGuid(), kNew2Id, ReviewQuality.ButtonForgot, 1800), CancellationToken.None)).IsSuccess);

            var updatedQueue = await queueSvc.GetTodayQueueAsync(CancellationToken.None);
            Assert.True(updatedQueue.IsSuccess);
            Assert.Equal(0, updatedQueue.Value!.NewCardsCount);
            Assert.Equal(3, updatedQueue.Value.ReviewCardsCount);
            Assert.Equal(2, updatedQueue.Value.CompletedToday);
            Assert.Equal([QueueItemKind.Overdue, QueueItemKind.Overdue, QueueItemKind.Review], updatedQueue.Value.Items.Select(i => i.Kind));
            Assert.Equal([kOverdueId, kNew2Id, kDueTodayId], updatedQueue.Value.Items.Select(i => i.KanjiId));

            var persistedQueue = await ctx.DailyQueues.AsNoTracking().SingleAsync(q => q.UserId == userId && q.Date == today);
            Assert.Equal(0, persistedQueue.NewCardsCount);
            Assert.Equal(3, persistedQueue.ReviewCardsCount);
            Assert.Equal(2, persistedQueue.CompletedCount);
        }
    }

    /// <summary>
    /// Kiểm chứng cơ chế điều chỉnh khi tồn đọng (backlog throttling &amp; recovery):
    /// - Khi tồn đọng trung bình (20 thẻ quá hạn với mục tiêu 10 thẻ mới): tự động giảm một nửa xuống còn 5 thẻ mới.
    /// - Khi tồn đọng nặng (30 thẻ quá hạn với mục tiêu 10 thẻ mới): tạm dừng cấp thẻ mới (0 thẻ mới);
    ///   sau khi học viên ôn giải quyết bớt 22 thẻ tồn đọng (còn 8 &lt;= ngưỡng 10), gọi lại GetTodayQueueAsync
    ///   tự động mở khóa bù đủ 10 thẻ mới và cập nhật đồng bộ bảng DailyQueues + RemainingNew trên ReviewResult.
    /// </summary>
    [Fact]
    [Trait("Requirement", "FR-004")]
    public async Task GetTodayQueueAsync_throttles_new_cards_under_moderate_and_heavy_backlog_and_recovers_once_backlog_is_cleared()
    {
        var today = new DateOnly(2026, 12, 13);
        var clock = new MutableTimeProvider(new DateTimeOffset(2026, 12, 13, 8, 0, 0, TimeSpan.Zero));

        // 1. Kịch bản tồn đọng trung bình: DailyNewCardGoal = 10, tồn đọng 20 thẻ quá hạn -> chỉ tự động nạp 5 thẻ mới (50%)
        var moderateDb = new TestDb();
        Guid moderateUserId;
        await using (var seed = moderateDb.NewContext())
        {
            var user = new User("moderate@renmei.vn", "hash", null, "UTC", clock.CurrentUtcNow.UtcDateTime, dailyNewCardGoal: 10);
            user.AddRole(RoleIds.User);
            seed.Users.Add(user);

            var allKanji = Enumerable.Range(1, 35)
                .Select(i => KanjiBuilder.Create(char.ConvertFromUtf32(0x4E00 + i), level: 5, status: KanjiStatus.Published, hanViet: $"chữ {i}"))
                .ToList();
            seed.Kanji.AddRange(allKanji);
            await seed.SaveChangesAsync();

            foreach (var k in allKanji.Take(20))
            {
                var p = new UserKanjiProgress(user.Id, k.Id);
                var log = p.RecordReview(Guid.NewGuid(), ReviewQuality.ButtonGood, 800, today.AddDays(-5), clock.CurrentUtcNow.UtcDateTime.AddDays(-5));
                seed.UserKanjiProgress.Add(p);
                seed.ReviewLogs.Add(log);
            }

            await seed.SaveChangesAsync();
            moderateUserId = user.Id;
        }

        await using (var ctx = moderateDb.NewContext())
        {
            var sut = new DailyQueueService(ctx, new ConfigurableCurrentUser(moderateUserId), new CapturingLogger<DailyQueueService>(), clock);
            var moderateQueue = await sut.GetTodayQueueAsync(CancellationToken.None);

            Assert.True(moderateQueue.IsSuccess);
            Assert.Equal(20, moderateQueue.Value!.ReviewCardsCount);
            Assert.Equal(5, moderateQueue.Value.NewCardsCount);
            Assert.Equal(10, moderateQueue.Value.DailyGoal);
        }

        // 2. Kịch bản tồn đọng nặng (30 thẻ quá hạn) -> tạm dừng 0 thẻ mới, sau đó dọn 22 thẻ tồn đọng -> phục hồi đủ 10 thẻ mới
        var heavyDb = new TestDb();
        Guid heavyUserId;
        var overdueKanjiIds = new List<int>();
        await using (var seed = heavyDb.NewContext())
        {
            var user = new User("heavy@renmei.vn", "hash", null, "UTC", clock.CurrentUtcNow.UtcDateTime, dailyNewCardGoal: 10);
            user.AddRole(RoleIds.User);
            seed.Users.Add(user);

            var allKanji = Enumerable.Range(1, 45)
                .Select(i => KanjiBuilder.Create(char.ConvertFromUtf32(0x4F00 + i), level: 5, status: KanjiStatus.Published, hanViet: $"hán {i}"))
                .ToList();
            seed.Kanji.AddRange(allKanji);
            await seed.SaveChangesAsync();

            foreach (var k in allKanji.Take(30))
            {
                var p = new UserKanjiProgress(user.Id, k.Id);
                var log = p.RecordReview(Guid.NewGuid(), ReviewQuality.ButtonGood, 800, today.AddDays(-4), clock.CurrentUtcNow.UtcDateTime.AddDays(-4));
                seed.UserKanjiProgress.Add(p);
                seed.ReviewLogs.Add(log);
                overdueKanjiIds.Add(k.Id);
            }

            await seed.SaveChangesAsync();
            heavyUserId = user.Id;
        }

        var currentUser = new ConfigurableCurrentUser(heavyUserId);
        await using (var ctx = heavyDb.NewContext())
        {
            var queueSvc = new DailyQueueService(ctx, currentUser, new CapturingLogger<DailyQueueService>(), clock);
            var sm2Svc = new Sm2EngineService(ctx, currentUser, new CapturingLogger<Sm2EngineService>(), clock);

            // Lúc đầu có 30 thẻ quá hạn -> NewCardsCount bị kìm về đúng 0
            var throttled = await queueSvc.GetTodayQueueAsync(CancellationToken.None);
            Assert.True(throttled.IsSuccess);
            Assert.Equal(30, throttled.Value!.ReviewCardsCount);
            Assert.Equal(0, throttled.Value.NewCardsCount);

            // Học viên ôn nhớ 22 thẻ quá hạn -> tồn đọng giảm còn 8 (<= ngưỡng mềm 10)
            foreach (var kanjiId in overdueKanjiIds.Take(22))
            {
                var rev = await sm2Svc.SubmitReviewAsync(new ReviewRequest(Guid.NewGuid(), kanjiId, ReviewQuality.ButtonGood, 750), CancellationToken.None);
                Assert.True(rev.IsSuccess);
            }

            // Gọi lại GetTodayQueueAsync trong ngày -> tự động mở khóa bù đủ 10 thẻ mới!
            var recovered = await queueSvc.GetTodayQueueAsync(CancellationToken.None);
            Assert.True(recovered.IsSuccess);
            Assert.Equal(8, recovered.Value!.ReviewCardsCount);
            Assert.Equal(10, recovered.Value.NewCardsCount);
            Assert.Equal(22, recovered.Value.CompletedToday);

            // Chấm 1 thẻ mới vừa mở -> ReviewResult trả ngay RemainingNew = 9, RemainingReview = 8 và đồng bộ DailyQueues
            var firstNewId = recovered.Value.Items.First(i => i.Kind == QueueItemKind.New).KanjiId;
            var newRev = await sm2Svc.SubmitReviewAsync(new ReviewRequest(Guid.NewGuid(), firstNewId, ReviewQuality.ButtonGood, 800), CancellationToken.None);
            Assert.True(newRev.IsSuccess);
            Assert.Equal(9, newRev.Value!.RemainingNew);
            Assert.Equal(8, newRev.Value.RemainingReview);

            var dbRecord = await ctx.DailyQueues.AsNoTracking().SingleAsync(q => q.UserId == heavyUserId && q.Date == today);
            Assert.Equal(9, dbRecord.NewCardsCount);
            Assert.Equal(8, dbRecord.ReviewCardsCount);
            Assert.Equal(23, dbRecord.CompletedCount);
        }
    }

    /// <summary>
    /// Kiểm chứng đầy đủ tiêu chí FR-004 AC-03 khi bước sang ngày mới:
    /// 1. Quét toàn bộ chữ bị "Quên" từ hôm trước + chữ quá hạn từ ngày cũ lên đầu (Overdue, sắp xếp quá hạn lâu nhất trước).
    /// 2. Tiếp theo là toàn bộ bài ôn đúng hạn hôm nay (Review, ưu tiên Interval ngắn trước Interval dài).
    /// 3. Cuối cùng là các chữ Kanji mới theo đúng hạn mức mục tiêu ngày (DailyNewCardGoal), loại bỏ thẻ hẹn trong tương lai.
    /// 4. Nếu người dùng giảm DailyNewCardGoal khi còn thẻ mới tồn từ hôm trước, tự động thu hồi phần dư chưa học để không vượt mục tiêu ngày mới.
    /// </summary>
    [Fact]
    [Trait("Requirement", "FR-004")]
    public async Task NewDayRollover_AC03_prioritizes_all_Forgotten_and_Overdue_then_DueToday_Reviews_then_New_cards_capped_by_DailyGoal()
    {
        var day0 = new DateOnly(2026, 12, 17);
        var day1 = new DateOnly(2026, 12, 18);
        var clock = new MutableTimeProvider(new DateTimeOffset(2026, 12, 17, 14, 0, 0, TimeSpan.Zero));

        var db = new TestDb();
        Guid userId;
        int kOverdueOldId, kForgottenYesterdayId, kDueTodayShortId, kDueTodayLongId, kFutureId;
        int kCarryNew1Id, kCarryNew2Id, kPoolNew3Id, kPoolNew4Id;

        await using (var seed = db.NewContext())
        {
            var user = new User("ac03-rollover@renmei.vn", "hash", "Học Viên AC03", "UTC", clock.CurrentUtcNow.UtcDateTime, dailyNewCardGoal: 3);
            user.AddRole(RoleIds.User);

            var kOverdueOld = KanjiBuilder.Create("旧", level: 5, status: KanjiStatus.Published, hanViet: "cựu");
            var kForgottenYesterday = KanjiBuilder.Create("忘", level: 5, status: KanjiStatus.Published, hanViet: "vong");
            var kDueTodayShort = KanjiBuilder.Create("今", level: 5, status: KanjiStatus.Published, hanViet: "kim");
            var kDueTodayLong = KanjiBuilder.Create("久", level: 5, status: KanjiStatus.Published, hanViet: "cửu");
            var kFuture = KanjiBuilder.Create("来", level: 5, status: KanjiStatus.Published, hanViet: "lai");
            var kCarryNew1 = KanjiBuilder.Create("一", level: 5, status: KanjiStatus.Published, hanViet: "nhất");
            var kCarryNew2 = KanjiBuilder.Create("二", level: 5, status: KanjiStatus.Published, hanViet: "nhị");
            var kPoolNew3 = KanjiBuilder.Create("三", level: 5, status: KanjiStatus.Published, hanViet: "tam");
            var kPoolNew4 = KanjiBuilder.Create("四", level: 5, status: KanjiStatus.Published, hanViet: "tứ");

            seed.Users.Add(user);
            seed.Kanji.AddRange(kOverdueOld, kForgottenYesterday, kDueTodayShort, kDueTodayLong, kFuture, kCarryNew1, kCarryNew2, kPoolNew3, kPoolNew4);
            await seed.SaveChangesAsync();

            // 1. Thẻ quá hạn từ 14/12 (DueDate = 15/12 < 18/12)
            var pOverdueOld = new UserKanjiProgress(user.Id, kOverdueOld.Id);
            var logOverdue = pOverdueOld.RecordReview(Guid.NewGuid(), ReviewQuality.ButtonGood, 800, new DateOnly(2026, 12, 14), new DateTime(2026, 12, 14, 9, 0, 0, DateTimeKind.Utc));

            // 2. Thẻ bị bấm "Quên" vào hôm qua 17/12 chưa kịp ôn lại (DueDate = 17/12 < 18/12, LapseCount = 1)
            var pForgotten = new UserKanjiProgress(user.Id, kForgottenYesterday.Id);
            var logForgot = pForgotten.RecordReview(Guid.NewGuid(), ReviewQuality.ButtonForgot, 1600, day0, new DateTime(2026, 12, 17, 13, 0, 0, DateTimeKind.Utc));

            // 3. Thẻ ôn đúng hạn hôm nay 18/12 với Interval = 1 ngày (ôn lần 1 vào 17/12)
            var pDueShort = new UserKanjiProgress(user.Id, kDueTodayShort.Id);
            var logShort = pDueShort.RecordReview(Guid.NewGuid(), ReviewQuality.ButtonGood, 850, day0, new DateTime(2026, 12, 17, 10, 0, 0, DateTimeKind.Utc));

            // 4. Thẻ ôn đúng hạn hôm nay 18/12 với Interval = 6 ngày (ôn lần 1 vào 11/12, lần 2 vào 12/12 -> DueDate = 18/12)
            var pDueLong = new UserKanjiProgress(user.Id, kDueTodayLong.Id);
            var logLong1 = pDueLong.RecordReview(Guid.NewGuid(), ReviewQuality.ButtonGood, 800, new DateOnly(2026, 12, 11), new DateTime(2026, 12, 11, 9, 0, 0, DateTimeKind.Utc));
            var logLong2 = pDueLong.RecordReview(Guid.NewGuid(), ReviewQuality.ButtonGood, 800, new DateOnly(2026, 12, 12), new DateTime(2026, 12, 12, 9, 0, 0, DateTimeKind.Utc));

            // 5. Thẻ hẹn trong tương lai (ôn lần 2 vào 17/12 -> DueDate = 23/12 > 18/12 -> không được nạp vào hôm nay)
            var pFuture = new UserKanjiProgress(user.Id, kFuture.Id);
            var logFut1 = pFuture.RecordReview(Guid.NewGuid(), ReviewQuality.ButtonGood, 800, new DateOnly(2026, 12, 16), new DateTime(2026, 12, 16, 9, 0, 0, DateTimeKind.Utc));
            var logFut2 = pFuture.RecordReview(Guid.NewGuid(), ReviewQuality.ButtonGood, 800, day0, new DateTime(2026, 12, 17, 11, 0, 0, DateTimeKind.Utc));

            // 6. Hai thẻ mới mở từ hôm qua 17/12 nhưng học viên chưa học (LastReviewedAt == null)
            var pCarry1 = new UserKanjiProgress(user.Id, kCarryNew1.Id);
            pCarry1.StartLearning(day0);
            var pCarry2 = new UserKanjiProgress(user.Id, kCarryNew2.Id);
            pCarry2.StartLearning(day0);

            seed.UserKanjiProgress.AddRange(pOverdueOld, pForgotten, pDueShort, pDueLong, pFuture, pCarry1, pCarry2);
            seed.ReviewLogs.AddRange(logOverdue, logForgot, logShort, logLong1, logLong2, logFut1, logFut2);
            await seed.SaveChangesAsync();

            userId = user.Id;
            kOverdueOldId = kOverdueOld.Id;
            kForgottenYesterdayId = kForgottenYesterday.Id;
            kDueTodayShortId = kDueTodayShort.Id;
            kDueTodayLongId = kDueTodayLong.Id;
            kFutureId = kFuture.Id;
            kCarryNew1Id = kCarryNew1.Id;
            kCarryNew2Id = kCarryNew2.Id;
            kPoolNew3Id = kPoolNew3.Id;
            kPoolNew4Id = kPoolNew4.Id;
        }

        // Bước sang ngày mới 18/12 (08:00 UTC)
        clock.CurrentUtcNow = new DateTimeOffset(2026, 12, 18, 8, 0, 0, TimeSpan.Zero);
        var currentUser = new ConfigurableCurrentUser(userId);

        await using (var day1Ctx = db.NewContext())
        {
            var sut = new DailyQueueService(day1Ctx, currentUser, new CapturingLogger<DailyQueueService>(), clock);
            var queueRes = await sut.GetTodayQueueAsync(CancellationToken.None);

            Assert.True(queueRes.IsSuccess);
            var queue = queueRes.Value!;

            Assert.Equal(day1, queue.Date);
            Assert.Equal(3, queue.DailyGoal);
            Assert.Equal(4, queue.ReviewCardsCount); // 2 Overdue + 2 DueToday Review
            Assert.Equal(3, queue.NewCardsCount);    // 2 thẻ tồn chưa học + 1 thẻ nạp bù = đúng 3 theo mục tiêu ngày (không lấy kPoolNew4Id!)
            Assert.Equal(0, queue.CompletedToday);

            Assert.Equal(
                [
                    QueueItemKind.Overdue,
                    QueueItemKind.Overdue,
                    QueueItemKind.Review,
                    QueueItemKind.Review,
                    QueueItemKind.New,
                    QueueItemKind.New,
                    QueueItemKind.New
                ],
                queue.Items.Select(i => i.Kind));

            Assert.Equal(
                [
                    kOverdueOldId,
                    kForgottenYesterdayId,
                    kDueTodayShortId,
                    kDueTodayLongId,
                    kCarryNew1Id,
                    kCarryNew2Id,
                    kPoolNew3Id
                ],
                queue.Items.Select(i => i.KanjiId));

            Assert.DoesNotContain(queue.Items, i => i.KanjiId == kFutureId || i.KanjiId == kPoolNew4Id);
            Assert.All(queue.Items.Where(i => i.Kind == QueueItemKind.New), i => Assert.Equal(day1, i.DueDate));
        }

        // Người dùng hạ mục tiêu ngày từ 3 xuống 1 -> gọi lại GetTodayQueueAsync chỉ giữ đúng 1 thẻ mới theo mục tiêu đã hạ!
        await using (var lowerGoalCtx = db.NewContext())
        {
            var trackedUser = await lowerGoalCtx.Users.SingleAsync(u => u.Id == userId);
            trackedUser.SetDailyNewCardGoal(1);
            await lowerGoalCtx.SaveChangesAsync();
        }

        await using (var trimmedCtx = db.NewContext())
        {
            var sut = new DailyQueueService(trimmedCtx, currentUser, new CapturingLogger<DailyQueueService>(), clock);
            var trimmed = await sut.GetTodayQueueAsync(CancellationToken.None);

            Assert.True(trimmed.IsSuccess);
            Assert.Equal(1, trimmed.Value!.DailyGoal);
            Assert.Equal(4, trimmed.Value.ReviewCardsCount);
            Assert.Equal(1, trimmed.Value.NewCardsCount);
            Assert.Equal(
                [kOverdueOldId, kForgottenYesterdayId, kDueTodayShortId, kDueTodayLongId, kCarryNew1Id],
                trimmed.Value.Items.Select(i => i.KanjiId));
        }
    }
}
