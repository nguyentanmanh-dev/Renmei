using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Renmei.Application.Abstractions;
using Renmei.Application.Features.Learning;
using Renmei.Application.Features.Stats;
using Renmei.Application.Tests.Support;
using Renmei.Domain.Enums;
using Renmei.Domain.Learning;
using Renmei.Domain.Users;

namespace Renmei.Application.Tests.Features.Stats;

public sealed class StatsAndStreakServiceTests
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

    private sealed class NullLogger<T> : ILogger<T>
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => false;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
        }
    }

    [Fact]
    [Trait("Requirement", "FR-004")]
    [Trait("Requirement", "FR-006")]
    [Trait("Requirement", "NFR-002")]
    public async Task GetSummaryAsync_and_GetStreakAsync_reject_unauthenticated_and_locked_users()
    {
        var db = new TestDb();
        var clock = new MutableTimeProvider(new DateTimeOffset(2026, 12, 19, 8, 0, 0, TimeSpan.Zero));
        Guid lockedUserId;

        await using (var seed = db.NewContext())
        {
            var adminId = Guid.NewGuid();
            var lockedUser = new User("locked-stats@renmei.vn", "hash", "Locked", new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc), emailConfirmed: true);
            lockedUser.AddRole(RoleIds.User);
            lockedUser.UpdateStatusByAdmin(UserStatus.Locked, adminId);

            seed.Users.Add(lockedUser);
            await seed.SaveChangesAsync();
            lockedUserId = lockedUser.Id;
        }

        await using (var unauthCtx = db.NewContext())
        {
            var statsSvc = new StatsService(unauthCtx, new ConfigurableCurrentUser(null), new NullLogger<StatsService>(), clock);
            var streakSvc = new StreakService(unauthCtx, new ConfigurableCurrentUser(Guid.Empty), new NullLogger<StreakService>(), clock);

            var statsRes = await statsSvc.GetSummaryAsync(CancellationToken.None);
            var streakRes = await streakSvc.GetStreakAsync(CancellationToken.None);

            Assert.False(statsRes.IsSuccess);
            Assert.Equal(StatsError.Unauthorized, statsRes.Error);
            Assert.False(streakRes.IsSuccess);
            Assert.Equal(StatsError.Unauthorized, streakRes.Error);
        }

        await using (var lockedCtx = db.NewContext())
        {
            var currentUser = new ConfigurableCurrentUser(lockedUserId);
            var statsSvc = new StatsService(lockedCtx, currentUser, new NullLogger<StatsService>(), clock);
            var streakSvc = new StreakService(lockedCtx, currentUser, new NullLogger<StreakService>(), clock);

            var statsRes = await statsSvc.GetSummaryAsync(CancellationToken.None);
            var streakRes = await streakSvc.GetStreakAsync(CancellationToken.None);

            Assert.False(statsRes.IsSuccess);
            Assert.Equal(StatsError.Unauthorized, statsRes.Error);
            Assert.False(streakRes.IsSuccess);
            Assert.Equal(StatsError.Unauthorized, streakRes.Error);
        }
    }

    [Fact]
    [Trait("Requirement", "FR-004")]
    [Trait("Requirement", "FR-006")]
    public async Task GetSummaryAsync_computes_7d_and_all_time_recall_rate_reviewsToday_and_N5_to_N1_level_progress_excluding_untouched_queue_and_non_published_Kanji()
    {
        var db = new TestDb();
        // Ngày học hiện tại: 19/12/2026 theo UTC -> cửa sổ 7 ngày là [13/12/2026 .. 19/12/2026]
        var clock = new MutableTimeProvider(new DateTimeOffset(2026, 12, 19, 10, 0, 0, TimeSpan.Zero));
        Guid userId;

        await using (var seed = db.NewContext())
        {
            var user = new User("stats-learner@renmei.vn", "hash", "Learner", "UTC", new DateTime(2026, 11, 1, 0, 0, 0, DateTimeKind.Utc));
            user.AddRole(RoleIds.User);
            user.SetCurrentLevel(4);

            var n5Mastered = KanjiBuilder.Create("日", level: 5, status: KanjiStatus.Published, hanViet: "nhật");
            var n5Review = KanjiBuilder.Create("月", level: 5, status: KanjiStatus.Published, hanViet: "nguyệt");
            var n5UntouchedQueue = KanjiBuilder.Create("火", level: 5, status: KanjiStatus.Published, hanViet: "hỏa");
            var n5Unstarted = KanjiBuilder.Create("水", level: 5, status: KanjiStatus.Published, hanViet: "thủy");
            var n5Draft = KanjiBuilder.Create("草", level: 5, status: KanjiStatus.Draft, hanViet: "thảo");

            var n4LearningForgot = KanjiBuilder.Create("会", level: 4, status: KanjiStatus.Published, hanViet: "hội");
            var n4Unstarted = KanjiBuilder.Create("社", level: 4, status: KanjiStatus.Published, hanViet: "xã");
            var n3Published = KanjiBuilder.Create("政", level: 3, status: KanjiStatus.Published, hanViet: "chính");

            seed.Users.Add(user);
            seed.Kanji.AddRange(n5Mastered, n5Review, n5UntouchedQueue, n5Unstarted, n5Draft, n4LearningForgot, n4Unstarted, n3Published);
            await seed.SaveChangesAsync();

            // 1. n5Mastered: 2 lượt cũ ngoài cửa sổ 7 ngày (20/11 & 21/11, đều Nhớ), và lượt 3 vào 15/12 (trong cửa sổ 7 ngày, Nhớ, trễ hạn -> Interval >= 21 -> Mastered)
            var pMastered = new UserKanjiProgress(user.Id, n5Mastered.Id);
            var l1 = pMastered.RecordReview(Guid.NewGuid(), ReviewQuality.ButtonGood, 800, new DateOnly(2026, 11, 20), new DateTime(2026, 11, 20, 8, 0, 0, DateTimeKind.Utc));
            var l2 = pMastered.RecordReview(Guid.NewGuid(), ReviewQuality.ButtonGood, 800, new DateOnly(2026, 11, 21), new DateTime(2026, 11, 21, 8, 0, 0, DateTimeKind.Utc));
            var l3 = pMastered.RecordReview(Guid.NewGuid(), ReviewQuality.ButtonGood, 850, new DateOnly(2026, 12, 15), new DateTime(2026, 12, 15, 8, 0, 0, DateTimeKind.Utc));
            Assert.Equal(KanjiProgressState.Mastered, pMastered.State);

            // 2. n5Review: 1 lượt vào 18/12 (Nhớ) + 1 lượt vào hôm nay 19/12 (Dễ) => State = Review
            var pReview = new UserKanjiProgress(user.Id, n5Review.Id);
            var l4 = pReview.RecordReview(Guid.NewGuid(), ReviewQuality.ButtonGood, 900, new DateOnly(2026, 12, 18), new DateTime(2026, 12, 18, 9, 0, 0, DateTimeKind.Utc));
            var l5 = pReview.RecordReview(Guid.NewGuid(), ReviewQuality.ButtonEasy, 700, new DateOnly(2026, 12, 19), new DateTime(2026, 12, 19, 9, 0, 0, DateTimeKind.Utc));

            // 3. n5UntouchedQueue: vừa nạp vào hàng đợi ngày 19/12 nhưng chưa ôn -> không được tính vào Learned!
            var pUntouched = new UserKanjiProgress(user.Id, n5UntouchedQueue.Id);
            pUntouched.StartLearning(new DateOnly(2026, 12, 19));

            // 4. n4LearningForgot: 1 lượt vào hôm nay 19/12 bấm Quên (Rating = 1 < 3) => tính vào Learned của N4, giảm tỷ lệ nhớ 7 ngày
            var pN4Forgot = new UserKanjiProgress(user.Id, n4LearningForgot.Id);
            var l6 = pN4Forgot.RecordReview(Guid.NewGuid(), ReviewQuality.ButtonForgot, 1600, new DateOnly(2026, 12, 19), new DateTime(2026, 12, 19, 9, 30, 0, DateTimeKind.Utc));

            var streak = new UserStreak(user.Id);
            streak.RecordStudyActivity(new DateOnly(2026, 12, 18));
            streak.RecordStudyActivity(new DateOnly(2026, 12, 19));

            seed.UserKanjiProgress.AddRange(pMastered, pReview, pUntouched, pN4Forgot);
            seed.ReviewLogs.AddRange(l1, l2, l3, l4, l5, l6);
            seed.UserStreaks.Add(streak);
            await seed.SaveChangesAsync();

            userId = user.Id;
        }

        await using var queryCtx = db.NewContext();
        var sut = new StatsService(queryCtx, new ConfigurableCurrentUser(userId), new NullLogger<StatsService>(), clock);
        var res = await sut.GetSummaryAsync(CancellationToken.None);

        Assert.True(res.IsSuccess);
        var summary = res.Value!;

        // Trong cửa sổ 7 ngày [13/12..19/12]: có 4 lượt ôn (l3 Nhớ, l4 Nhớ, l5 Dễ, l6 Quên) -> recallRate7d = 3 / 4 = 0.75
        Assert.Equal(4, summary.TotalReviews7d);
        Assert.Equal(0.75, summary.RecallRate7d);
        // Toàn thời gian: 6 lượt ôn (5 Nhớ, 1 Quên) -> recallRateAllTime = 5 / 6 = 0.8333
        Assert.Equal(0.8333, summary.RecallRateAllTime);
        // Hôm nay 19/12 có 2 lượt ôn (l5 và l6)
        Assert.Equal(2, summary.ReviewsToday);
        // Tổng chữ đã học: N5 có 2 (n5Mastered + n5Review, bỏ qua n5UntouchedQueue và n5Draft), N4 có 1 (n4LearningForgot) => 3
        Assert.Equal(3, summary.LearnedCount);
        Assert.Equal(1, summary.MasteredCount);
        Assert.Equal(2, summary.Streak.CurrentStreak);
        Assert.Equal(2, summary.Streak.LongestStreak);

        Assert.Equal([5, 4, 3, 2, 1], summary.ByLevel.Select(x => x.Level));
        Assert.Equal(new LevelProgressDto(5, Learned: 2, Mastered: 1, Total: 4), summary.ByLevel[0]);
        Assert.Equal(new LevelProgressDto(4, Learned: 1, Mastered: 0, Total: 2), summary.ByLevel[1]);
        Assert.Equal(new LevelProgressDto(3, Learned: 0, Mastered: 0, Total: 1), summary.ByLevel[2]);
        Assert.Equal(new LevelProgressDto(2, Learned: 0, Mastered: 0, Total: 0), summary.ByLevel[3]);
        Assert.Equal(new LevelProgressDto(1, Learned: 0, Mastered: 0, Total: 0), summary.ByLevel[4]);
    }

    /// <summary>
    /// Kiểm chứng ranh giới múi giờ 23:59 -> 00:01 Asia/Ho_Chi_Minh (UTC+7) cùng chu kỳ StreakFreeze &amp; reset (FR-006 AC-01..AC-03).
    /// </summary>
    [Fact]
    [Trait("Requirement", "FR-003")]
    [Trait("Requirement", "FR-006")]
    public async Task StreakService_and_Sm2EngineService_respect_Asia_Ho_Chi_Minh_23_59_to_00_01_boundary_consume_StreakFreeze_idempotently_and_reset_when_freezes_exhausted()
    {
        var db = new TestDb();
        // 16:59 UTC ngày 18/12/2026 = 23:59 giờ Việt Nam ngày 18/12/2026
        var clock = new MutableTimeProvider(new DateTimeOffset(2026, 12, 18, 16, 59, 0, TimeSpan.Zero));
        Guid userId;
        int kanji1Id;
        int kanji2Id;

        await using (var seed = db.NewContext())
        {
            var user = new User("vn-streak@renmei.vn", "hash", "Minh", "Asia/Ho_Chi_Minh", new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc));
            user.AddRole(RoleIds.User);

            var k1 = KanjiBuilder.Create("一", level: 5, status: KanjiStatus.Published, hanViet: "nhất");
            var k2 = KanjiBuilder.Create("二", level: 5, status: KanjiStatus.Published, hanViet: "nhị");

            seed.Users.Add(user);
            seed.Kanji.AddRange(k1, k2);
            await seed.SaveChangesAsync();

            userId = user.Id;
            kanji1Id = k1.Id;
            kanji2Id = k2.Id;
        }

        var currentUser = new ConfigurableCurrentUser(userId);

        // 1. Ôn lúc 23:59 ngày 18/12 giờ VN -> CurrentStreak = 1, StreakIncreasedNow = true
        await using (var ctx1 = db.NewContext())
        {
            var sm2 = new Sm2EngineService(ctx1, currentUser, new NullLogger<Sm2EngineService>(), clock);
            var r1 = await sm2.SubmitReviewAsync(new ReviewRequest(Guid.NewGuid(), kanji1Id, ReviewQuality.ButtonGood, 800), CancellationToken.None);

            Assert.True(r1.IsSuccess);
            Assert.NotNull(r1.Value!.Streak);
            Assert.Equal(1, r1.Value.Streak!.CurrentStreak);
            Assert.Equal(new DateOnly(2026, 12, 18), r1.Value.Streak.LastStudyDate);
            Assert.True(r1.Value.Streak.StreakIncreasedNow);
        }

        // 2. Chỉ 2 phút sau (17:01 UTC = 00:01 ngày 19/12 giờ VN): đã bước sang ngày học mới ở VN -> CurrentStreak = 2, StreakIncreasedNow = true!
        clock.CurrentUtcNow = new DateTimeOffset(2026, 12, 18, 17, 1, 0, TimeSpan.Zero);
        var eventOnDec19 = Guid.NewGuid();
        await using (var ctx2 = db.NewContext())
        {
            var sm2 = new Sm2EngineService(ctx2, currentUser, new NullLogger<Sm2EngineService>(), clock);
            var r2 = await sm2.SubmitReviewAsync(new ReviewRequest(eventOnDec19, kanji2Id, ReviewQuality.ButtonGood, 750), CancellationToken.None);

            Assert.True(r2.IsSuccess);
            Assert.Equal(2, r2.Value!.Streak!.CurrentStreak);
            Assert.Equal(2, r2.Value.Streak.LongestStreak);
            Assert.Equal(new DateOnly(2026, 12, 19), r2.Value.Streak.LastStudyDate);
            Assert.True(r2.Value.Streak.StreakIncreasedNow);

            // Gửi trùng lại cùng ClientEventId -> Duplicate = true, không cộng lặp streak và StreakIncreasedNow = false
            var dup = await sm2.SubmitReviewAsync(new ReviewRequest(eventOnDec19, kanji2Id, ReviewQuality.ButtonGood, 750), CancellationToken.None);
            Assert.True(dup.Value!.Duplicate);
            Assert.Equal(2, dup.Value.Streak!.CurrentStreak);
            Assert.False(dup.Value.Streak.StreakIncreasedNow);
        }

        // 3. Bỏ lỡ trọn ngày 20/12 giờ VN -> sang ngày 21/12 giờ VN (08:00 giờ VN = 01:00 UTC ngày 21/12):
        // Gọi GetStreakAsync lặp lại nhiều lần chỉ tiêu thụ đúng 1 StreakFreeze (3 -> 2), giữ nguyên CurrentStreak = 2 (AC-03)
        clock.CurrentUtcNow = new DateTimeOffset(2026, 12, 21, 1, 0, 0, TimeSpan.Zero);
        await using (var ctx3 = db.NewContext())
        {
            var streakSvc = new StreakService(ctx3, currentUser, new NullLogger<StreakService>(), clock);
            var firstCheck = await streakSvc.GetStreakAsync(CancellationToken.None);
            var secondCheck = await streakSvc.GetStreakAsync(CancellationToken.None);

            Assert.Equal(2, firstCheck.Value!.CurrentStreak);
            Assert.Equal(2, firstCheck.Value.StreakFreezeCount);
            Assert.Equal(firstCheck.Value, secondCheck.Value);
        }

        // 4. Bỏ lỡ tiếp 21/12, 22/12, 23/12 (tổng 4 ngày bỏ lỡ > 3 StreakFreeze) -> sang ngày 24/12 CurrentStreak tự động reset về 0 (AC-02)
        clock.CurrentUtcNow = new DateTimeOffset(2026, 12, 24, 1, 0, 0, TimeSpan.Zero);
        await using (var ctx4 = db.NewContext())
        {
            var streakSvc = new StreakService(ctx4, currentUser, new NullLogger<StreakService>(), clock);
            var broken = await streakSvc.GetStreakAsync(CancellationToken.None);

            Assert.Equal(0, broken.Value!.CurrentStreak);
            Assert.Equal(2, broken.Value.LongestStreak);
            Assert.Equal(0, broken.Value.StreakFreezeCount);
        }

        await using (var verifyDb = db.NewContext())
        {
            var persistedStreak = await verifyDb.UserStreaks.AsNoTracking().SingleAsync(s => s.UserId == userId);
            Assert.Equal(0, persistedStreak.CurrentStreak);
            Assert.Equal(2, persistedStreak.LongestStreak);
            Assert.Equal(0, persistedStreak.StreakFreezeCount);
        }
    }
}
