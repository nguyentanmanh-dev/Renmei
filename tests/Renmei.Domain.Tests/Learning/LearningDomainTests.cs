using Renmei.Domain.Learning;

namespace Renmei.Domain.Tests.Learning;

public sealed class LearningDomainTests
{
    private static readonly DateOnly BaseStudyDate = new(2026, 12, 7);
    private static readonly DateTime BaseReviewedAtUtc = new(2026, 12, 7, 13, 0, 0, DateTimeKind.Utc);

    [Theory]
    [Trait("Requirement", "FR-003")]
    [InlineData(-1, false)]
    [InlineData(0, true)]
    [InlineData(5, true)]
    [InlineData(6, false)]
    public void ReviewQuality_IsValid_enforces_zero_to_five_range(int rating, bool expected)
    {
        Assert.Equal(expected, ReviewQuality.IsValid(rating));
    }

    [Theory]
    [Trait("Requirement", "FR-003")]
    [InlineData(2, false)]
    [InlineData(3, true)]
    [InlineData(4, true)]
    public void ReviewQuality_IsRecall_checks_threshold_three(int rating, bool expected)
    {
        Assert.Equal(expected, ReviewQuality.IsRecall(rating));
    }

    [Fact]
    [Trait("Requirement", "FR-003")]
    public void ReviewQuality_button_constants_are_valid_and_forgot_is_not_recall()
    {
        Assert.True(ReviewQuality.IsValid(ReviewQuality.ButtonForgot));
        Assert.True(ReviewQuality.IsValid(ReviewQuality.ButtonHard));
        Assert.True(ReviewQuality.IsValid(ReviewQuality.ButtonGood));
        Assert.True(ReviewQuality.IsValid(ReviewQuality.ButtonEasy));
        Assert.False(ReviewQuality.IsRecall(ReviewQuality.ButtonForgot));
    }

    [Theory]
    [Trait("Requirement", "FR-003")]
    [InlineData(2.5, 5, 2.6)]
    [InlineData(2.5, 4, 2.5)]
    [InlineData(2.5, 3, 2.36)]
    [InlineData(2.5, 2, 2.18)]
    [InlineData(2.5, 1, 1.96)]
    [InlineData(2.5, 0, 1.7)]
    [InlineData(1.35, 1, 1.3)]
    [InlineData(1.3, 0, 1.3)]
    public void ReviewQuality_CalculateNextEaseFactor_computes_exact_sm2_deltas_and_clamps_to_1_3(
        double currentEase,
        int rating,
        double expectedEase)
    {
        Assert.Equal(expectedEase, ReviewQuality.CalculateNextEaseFactor(currentEase, rating));
    }

    [Fact]
    [Trait("Requirement", "FR-003")]
    public void ReviewQuality_CalculateNextEaseFactor_rejects_invalid_ease_or_rating()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => ReviewQuality.CalculateNextEaseFactor(1.29, 4));
        Assert.Throws<ArgumentOutOfRangeException>(() => ReviewQuality.CalculateNextEaseFactor(double.NaN, 4));
        Assert.Throws<ArgumentOutOfRangeException>(() => ReviewQuality.CalculateNextEaseFactor(double.PositiveInfinity, 4));
        Assert.Throws<ArgumentOutOfRangeException>(() => ReviewQuality.CalculateNextEaseFactor(2.5, -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => ReviewQuality.CalculateNextEaseFactor(2.5, 6));
    }

    [Fact]
    [Trait("Requirement", "FR-003")]
    public void ReviewLog_throws_when_rating_is_out_of_range()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new ReviewLog(Guid.NewGuid(), 1, Guid.NewGuid(), 6, 2.5, 2.5, 0, 1, 500, BaseReviewedAtUtc));
    }

    [Fact]
    [Trait("Requirement", "FR-003")]
    public void ReviewLog_throws_when_timeTakenMs_is_negative()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new ReviewLog(Guid.NewGuid(), 1, Guid.NewGuid(), 4, 2.5, 2.5, 0, 1, -1, BaseReviewedAtUtc));
    }

    [Fact]
    [Trait("Requirement", "FR-003")]
    public void ReviewLog_allows_null_timeTakenMs()
    {
        var log = new ReviewLog(Guid.NewGuid(), 1, Guid.NewGuid(), 4, 2.5, 2.5, 0, 1, null, BaseReviewedAtUtc);
        Assert.Null(log.TimeTakenMs);
    }

    [Fact]
    [Trait("Requirement", "FR-003")]
    [Trait("Requirement", "NFR-003")]
    public void ReviewLog_enforces_non_empty_ClientEventId_valid_bounds_and_MatchesContext()
    {
        var userId = Guid.NewGuid();
        var clientEventId = Guid.NewGuid();

        Assert.Throws<ArgumentException>(() =>
            new ReviewLog(Guid.Empty, 1, clientEventId, 4, 2.5, 2.5, 0, 1, 800, BaseReviewedAtUtc));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new ReviewLog(userId, 0, clientEventId, 4, 2.5, 2.5, 0, 1, 800, BaseReviewedAtUtc));
        Assert.Throws<ArgumentException>(() =>
            new ReviewLog(userId, 1, Guid.Empty, 4, 2.5, 2.5, 0, 1, 800, BaseReviewedAtUtc));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new ReviewLog(userId, 1, clientEventId, 4, 1.29, 2.5, 0, 1, 800, BaseReviewedAtUtc));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new ReviewLog(userId, 1, clientEventId, 4, 2.5, 1.2, 0, 1, 800, BaseReviewedAtUtc));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new ReviewLog(userId, 1, clientEventId, 4, 2.5, 2.5, -1, 1, 800, BaseReviewedAtUtc));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new ReviewLog(userId, 1, clientEventId, 4, 2.5, 2.5, 0, -1, 800, BaseReviewedAtUtc));

        var log = new ReviewLog(userId, 10, clientEventId, 4, 2.5, 2.5, 1, 6, 1250, BaseReviewedAtUtc);
        Assert.Equal(clientEventId, log.ClientEventId);
        Assert.True(log.MatchesContext(userId, 10));
        Assert.False(log.MatchesContext(Guid.NewGuid(), 10));
        Assert.False(log.MatchesContext(userId, 99));
    }

    [Fact]
    [Trait("Requirement", "FR-003")]
    public void KanjiProgressState_contains_Mastered()
    {
        Assert.True(Enum.IsDefined(KanjiProgressState.Mastered));
    }

    [Fact]
    [Trait("Requirement", "FR-003")]
    public void UserKanjiProgress_initializes_with_default_ease_and_new_state_and_guards_constructor()
    {
        Assert.Throws<ArgumentException>(() => new UserKanjiProgress(Guid.Empty, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => new UserKanjiProgress(Guid.NewGuid(), 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new UserKanjiProgress(Guid.NewGuid(), -5));

        var progress = new UserKanjiProgress(Guid.NewGuid(), 1);
        Assert.Equal(2.5, progress.EaseFactor);
        Assert.Equal(0, progress.IntervalDays);
        Assert.Equal(0, progress.Repetitions);
        Assert.Equal(0, progress.LapseCount);
        Assert.Null(progress.DueDate);
        Assert.Null(progress.LastReviewedAt);
        Assert.Equal(KanjiProgressState.New, progress.State);
        Assert.False(progress.IsLeech);
        Assert.False(progress.IsDueOnOrBefore(BaseStudyDate));
    }

    [Fact]
    [Trait("Requirement", "FR-004")]
    public void UserKanjiProgress_StartLearning_transitions_New_to_Learning_once()
    {
        var progress = new UserKanjiProgress(Guid.NewGuid(), 5);
        progress.StartLearning(BaseStudyDate);

        Assert.Equal(KanjiProgressState.Learning, progress.State);
        Assert.Equal(BaseStudyDate, progress.DueDate);
        Assert.True(progress.IsDueOnOrBefore(BaseStudyDate));

        // Gọi lại vào ngày khác không ghi đè DueDate hay State hiện có
        progress.StartLearning(BaseStudyDate.AddDays(3));
        Assert.Equal(BaseStudyDate, progress.DueDate);
    }

    [Fact]
    [Trait("Requirement", "FR-003")]
    public void UserKanjiProgress_RecordReview_progresses_intervals_handles_overdue_bonus_and_reaches_Mastered()
    {
        var userId = Guid.NewGuid();
        var progress = new UserKanjiProgress(userId, 12);

        // Chặn ClientEventId rỗng ngay trên Aggregate
        Assert.Throws<ArgumentException>(() =>
            progress.RecordReview(Guid.Empty, ReviewQuality.ButtonGood, 500, BaseStudyDate, BaseReviewedAtUtc));

        // Lần nhớ 1: Interval = 1 ngày, State = Learning (bước khởi đầu 1 ngày trước khi tốt nghiệp sang Review)
        var ev1 = Guid.NewGuid();
        var log1 = progress.RecordReview(ev1, ReviewQuality.ButtonGood, 1200, BaseStudyDate, BaseReviewedAtUtc);
        Assert.Equal(1, progress.Repetitions);
        Assert.Equal(1, progress.IntervalDays);
        Assert.Equal(2.5, progress.EaseFactor);
        Assert.Equal(KanjiProgressState.Learning, progress.State);
        Assert.Equal(BaseStudyDate.AddDays(1), progress.DueDate);
        Assert.Equal(BaseReviewedAtUtc, progress.LastReviewedAt);
        Assert.Equal(0, log1.PrevInterval);
        Assert.Equal(1, log1.NewInterval);
        Assert.Equal(ev1, log1.ClientEventId);

        // Lần nhớ 2 (đúng hạn ngày +1): Interval = 6 ngày, State = Review
        var day2 = BaseStudyDate.AddDays(1);
        var log2 = progress.RecordReview(Guid.NewGuid(), ReviewQuality.ButtonGood, 950, day2, BaseReviewedAtUtc.AddDays(1));
        Assert.Equal(2, progress.Repetitions);
        Assert.Equal(6, progress.IntervalDays);
        Assert.Equal(KanjiProgressState.Review, progress.State);
        Assert.Equal(day2.AddDays(6), progress.DueDate);
        Assert.Equal(1, log2.PrevInterval);
        Assert.Equal(6, log2.NewInterval);

        // Lần nhớ 3 (đúng hạn ngày +7): Interval = round(6 * 2.5) = 15 (< 21 nên vẫn là Review, chưa Mastered)
        var day3 = day2.AddDays(6);
        progress.RecordReview(Guid.NewGuid(), ReviewQuality.ButtonGood, 800, day3, BaseReviewedAtUtc.AddDays(7));
        Assert.Equal(3, progress.Repetitions);
        Assert.Equal(15, progress.IntervalDays);
        Assert.Equal(KanjiProgressState.Review, progress.State);

        // Lần nhớ 4 (ôn trễ N = 3 ngày -> FR-003 AC-05): Interval = round((15 + 3) * 2.5) = 45 (>= 21 & Repetitions >= 3 -> Mastered)
        var overdueStudyDate = progress.DueDate!.Value.AddDays(3);
        Assert.Equal(3, progress.GetOverdueDays(overdueStudyDate));
        var log4 = progress.RecordReview(Guid.NewGuid(), ReviewQuality.ButtonEasy, 700, overdueStudyDate, BaseReviewedAtUtc.AddDays(25));

        Assert.Equal(4, progress.Repetitions);
        Assert.Equal(45, progress.IntervalDays);
        Assert.Equal(2.6, progress.EaseFactor);
        Assert.Equal(KanjiProgressState.Mastered, progress.State);
        Assert.Equal(overdueStudyDate.AddDays(45), progress.DueDate);
        Assert.Equal(15, log4.PrevInterval);
        Assert.Equal(45, log4.NewInterval);
        Assert.Equal(2.5, log4.PrevEase);
        Assert.Equal(2.6, log4.NewEase);
    }

    [Fact]
    [Trait("Requirement", "FR-003")]
    public void UserKanjiProgress_RecordReview_on_lapse_resets_interval_returns_to_same_day_queue_and_flags_leech()
    {
        var progress = new UserKanjiProgress(Guid.NewGuid(), 25);
        progress.RecordReview(Guid.NewGuid(), ReviewQuality.ButtonGood, 900, BaseStudyDate, BaseReviewedAtUtc);
        progress.RecordReview(Guid.NewGuid(), ReviewQuality.ButtonGood, 900, BaseStudyDate.AddDays(1), BaseReviewedAtUtc.AddDays(1));
        Assert.Equal(2, progress.Repetitions);
        Assert.Equal(6, progress.IntervalDays);

        // Chọn "Quên" (FR-003 AC-02): reset Repetitions = 0, IntervalDays = 1, State = Learning, DueDate về ngay trong ngày
        var lapseDate = BaseStudyDate.AddDays(7);
        var lapseLog = progress.RecordReview(Guid.NewGuid(), ReviewQuality.ButtonForgot, 2500, lapseDate, BaseReviewedAtUtc.AddDays(7));

        Assert.Equal(0, progress.Repetitions);
        Assert.Equal(1, progress.IntervalDays);
        Assert.Equal(1, progress.LapseCount);
        Assert.Equal(KanjiProgressState.Learning, progress.State);
        Assert.Equal(lapseDate, progress.DueDate);
        Assert.True(progress.IsDueOnOrBefore(lapseDate));
        Assert.Equal(6, lapseLog.PrevInterval);
        Assert.Equal(1, lapseLog.NewInterval);
        Assert.False(progress.IsLeech);

        // Quên đủ ngưỡng LeechLapseThreshold (8 lần) -> gắn cờ IsLeech = true và EaseFactor không tụt dưới 1.3
        for (var i = 2; i <= ReviewQuality.LeechLapseThreshold; i++)
        {
            progress.RecordReview(Guid.NewGuid(), ReviewQuality.ButtonForgot, 1500, lapseDate, BaseReviewedAtUtc.AddDays(7).AddMinutes(i));
        }

        Assert.Equal(ReviewQuality.LeechLapseThreshold, progress.LapseCount);
        Assert.True(progress.IsLeech);
        Assert.Equal(ReviewQuality.MinEaseFactor, progress.EaseFactor);

        // Nhớ lại sau đó vẫn giữ cờ IsLeech để cảnh báo chữ khó (Repetitions = 1 -> Learning, lần 2 -> Review)
        progress.RecordReview(Guid.NewGuid(), ReviewQuality.ButtonGood, 1000, lapseDate, BaseReviewedAtUtc.AddDays(7).AddHours(1));
        Assert.True(progress.IsLeech);
        Assert.Equal(KanjiProgressState.Learning, progress.State);

        progress.RecordReview(Guid.NewGuid(), ReviewQuality.ButtonGood, 900, lapseDate.AddDays(1), BaseReviewedAtUtc.AddDays(8));
        Assert.True(progress.IsLeech);
        Assert.Equal(KanjiProgressState.Review, progress.State);
    }

    [Fact]
    [Trait("Requirement", "FR-003")]
    [Trait("Requirement", "NFR-003")]
    public void UserKanjiProgress_RecordReview_normalizes_timestamps_to_Utc_and_never_regresses_LastReviewedAt()
    {
        var progress = new UserKanjiProgress(Guid.NewGuid(), 30);
        var newerLocalTime = new DateTime(2026, 12, 10, 15, 0, 0, DateTimeKind.Utc).ToLocalTime();
        var olderUnspecifiedTime = new DateTime(2026, 12, 9, 10, 0, 0, DateTimeKind.Unspecified);

        var firstLog = progress.RecordReview(Guid.NewGuid(), ReviewQuality.ButtonGood, 800, BaseStudyDate, newerLocalTime);
        Assert.Equal(DateTimeKind.Utc, firstLog.ReviewedAt.Kind);
        Assert.Equal(DateTimeKind.Utc, progress.LastReviewedAt!.Value.Kind);
        var expectedLatestUtc = newerLocalTime.ToUniversalTime();
        Assert.Equal(expectedLatestUtc, progress.LastReviewedAt);

        // Bản ghi offline đến muộn hơn về mặt mạng nhưng có mốc thời gian cũ hơn vẫn lưu đúng ReviewedAt trên log mà không kéo lùi LastReviewedAt
        var replayedLog = progress.RecordReview(Guid.NewGuid(), ReviewQuality.ButtonGood, 800, BaseStudyDate.AddDays(1), olderUnspecifiedTime);
        Assert.Equal(DateTimeKind.Utc, replayedLog.ReviewedAt.Kind);
        Assert.Equal(DateTime.SpecifyKind(olderUnspecifiedTime, DateTimeKind.Utc), replayedLog.ReviewedAt);
        Assert.Equal(expectedLatestUtc, progress.LastReviewedAt);
    }

    [Fact]
    [Trait("Requirement", "FR-004")]
    public void StudyDateResolver_GetUtcDayRange_computes_exact_24h_UTC_bounds_for_Vietnam_and_UTC()
    {
        var studyDay = new DateOnly(2026, 12, 12);

        var (vnStartUtc, vnEndUtc) = StudyDateResolver.GetUtcDayRange(studyDay, "Asia/Ho_Chi_Minh");
        Assert.Equal(new DateTime(2026, 12, 11, 17, 0, 0, DateTimeKind.Utc), vnStartUtc);
        Assert.Equal(new DateTime(2026, 12, 12, 17, 0, 0, DateTimeKind.Utc), vnEndUtc);

        var (utcStart, utcEnd) = StudyDateResolver.GetUtcDayRange(studyDay, "UTC");
        Assert.Equal(new DateTime(2026, 12, 12, 0, 0, 0, DateTimeKind.Utc), utcStart);
        Assert.Equal(new DateTime(2026, 12, 13, 0, 0, 0, DateTimeKind.Utc), utcEnd);

        var (maxStart, maxEnd) = StudyDateResolver.GetUtcDayRange(DateOnly.MaxValue, "UTC");
        Assert.True(maxEnd > maxStart);
    }

    [Fact]
    [Trait("Requirement", "FR-004")]
    public void DailyQueue_entity_enforces_non_empty_user_non_negative_counts_and_syncs_counters()
    {
        var userId = Guid.NewGuid();
        var day = new DateOnly(2026, 12, 13);

        Assert.Throws<ArgumentException>(() => new DailyQueue(Guid.Empty, day));
        Assert.Throws<ArgumentOutOfRangeException>(() => new DailyQueue(userId, day, newCardsCount: -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => new DailyQueue(userId, day, reviewCardsCount: -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => new DailyQueue(userId, day, completedCount: -1));

        var queue = new DailyQueue(userId, day, newCardsCount: 5, reviewCardsCount: 8, completedCount: 2);
        Assert.NotEqual(Guid.Empty, queue.Id);
        Assert.Equal(userId, queue.UserId);
        Assert.Equal(day, queue.Date);
        Assert.Equal(13, queue.TotalRemainingCount);

        queue.SyncCounts(newCardsCount: 3, reviewCardsCount: 6, completedCount: 6);
        Assert.Equal(3, queue.NewCardsCount);
        Assert.Equal(6, queue.ReviewCardsCount);
        Assert.Equal(6, queue.CompletedCount);
        Assert.Equal(9, queue.TotalRemainingCount);

        Assert.Throws<ArgumentOutOfRangeException>(() => queue.SyncCounts(-1, 0, 0));
    }

    [Theory]
    [Trait("Requirement", "FR-004")]
    [InlineData(10, 0, 0, 10)]   // Không tồn đọng -> đủ 100% mục tiêu (10 thẻ mới)
    [InlineData(10, 10, 15, 10)] // Chạm biên mềm overdue = 10, tổng ôn = 25 <= 30 -> vẫn đủ 10 thẻ mới
    [InlineData(2, 1, 1, 2)]     // Mục tiêu nhỏ (2), 1 thẻ quá hạn (< sàn mềm 5) -> vẫn đủ 2 thẻ mới
    [InlineData(10, 15, 0, 8)]   // Tồn đọng vừa (15/30): giảm tuyến tính còn round(10 * 15/20) = 8 thẻ mới
    [InlineData(10, 20, 4, 5)]   // Tồn đọng 20 thẻ quá hạn (giữa [10..30]) -> giảm một nửa còn 5 thẻ mới
    [InlineData(10, 25, 0, 3)]   // Tồn đọng cao (25/30) -> giảm mạnh còn 3 thẻ mới
    [InlineData(10, 30, 0, 0)]   // Chạm trần tồn đọng (30) -> tạm dừng nạp tự động thẻ mới (0)
    [InlineData(10, 45, 12, 0)]  // Vượt xa trần tồn đọng -> 0 thẻ mới
    [InlineData(10, 0, 40, 5)]   // Không trễ hạn nhưng dồn 40 thẻ đúng hạn hôm nay (giữa [30..50]) -> còn 5 thẻ mới
    [InlineData(10, 0, 50, 0)]   // Dồn 50 thẻ đúng hạn hôm nay -> tạm dừng thẻ mới (0)
    public void DailyQueuePolicy_CalculateAdjustedNewCardGoal_tapers_and_pauses_new_cards_under_review_backlog(
        int dailyGoal,
        int overdueCount,
        int dueTodayCount,
        int expectedAdjustedGoal)
    {
        Assert.Equal(
            expectedAdjustedGoal,
            DailyQueuePolicy.CalculateAdjustedNewCardGoal(dailyGoal, overdueCount, dueTodayCount));
    }

    [Fact]
    [Trait("Requirement", "FR-004")]
    public void DailyQueuePolicy_rejects_non_positive_goal_or_negative_backlog_counts()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => DailyQueuePolicy.CalculateAdjustedNewCardGoal(0, 0, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => DailyQueuePolicy.CalculateAdjustedNewCardGoal(-5, 0, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => DailyQueuePolicy.CalculateAdjustedNewCardGoal(10, -1, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => DailyQueuePolicy.CalculateAdjustedNewCardGoal(10, 0, -1));
    }
}
