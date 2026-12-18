using Renmei.Domain.Learning;

namespace Renmei.Domain.Tests.Learning;

public sealed class DailyQueuePriorityPolicyTests
{
    private static readonly DateOnly Today = new(2026, 12, 18);
    private static readonly DateTime ReviewedUtc = new(2026, 12, 17, 10, 0, 0, DateTimeKind.Utc);

    [Fact]
    [Trait("Requirement", "FR-004")]
    public void ClassifyCard_categorizes_Overdue_ForgottenToday_DueTodayReview_and_UntouchedNew_accurately()
    {
        var userId = Guid.NewGuid();

        // Chưa mở khóa học (State = New) -> từ chối phân loại vào hàng đợi đến hạn
        var unstarted = new UserKanjiProgress(userId, kanjiId: 1);
        Assert.Throws<ArgumentException>(() => DailyQueuePolicy.ClassifyCard(unstarted, Today));

        // Thẻ mới mở khóa chưa từng ôn tập (kể cả mở từ hôm qua) -> vẫn là New, không bị coi nhầm thành Overdue
        var untouchedYesterday = new UserKanjiProgress(userId, kanjiId: 2);
        untouchedYesterday.StartLearning(Today.AddDays(-1));
        Assert.Equal(DailyQueuePriorityGroup.New, DailyQueuePolicy.ClassifyCard(untouchedYesterday, Today));

        // Thẻ vừa bấm "Quên" ngay trong hôm nay (DueDate == Today, LapseCount > 0, Repetitions == 0) -> nhóm ưu tiên số 1 Overdue
        var forgottenToday = new UserKanjiProgress(userId, kanjiId: 3);
        forgottenToday.RecordReview(Guid.NewGuid(), ReviewQuality.ButtonForgot, 1500, Today, ReviewedUtc.AddDays(1));
        Assert.Equal(DailyQueuePriorityGroup.Overdue, DailyQueuePolicy.ClassifyCard(forgottenToday, Today));

        // Thẻ quá hạn từ ngày cũ (DueDate < Today) -> nhóm ưu tiên số 1 Overdue
        var overdueFromPast = new UserKanjiProgress(userId, kanjiId: 4);
        overdueFromPast.RecordReview(Guid.NewGuid(), ReviewQuality.ButtonGood, 900, Today.AddDays(-3), ReviewedUtc.AddDays(-2));
        Assert.Equal(DailyQueuePriorityGroup.Overdue, DailyQueuePolicy.ClassifyCard(overdueFromPast, Today));

        // Thẻ đến hạn đúng hôm nay (DueDate == Today, Repetitions >= 1) -> nhóm ưu tiên số 2 DueTodayReview
        var dueToday = new UserKanjiProgress(userId, kanjiId: 5);
        dueToday.RecordReview(Guid.NewGuid(), ReviewQuality.ButtonGood, 900, Today.AddDays(-1), ReviewedUtc);
        Assert.Equal(Today, dueToday.DueDate);
        Assert.Equal(DailyQueuePriorityGroup.DueTodayReview, DailyQueuePolicy.ClassifyCard(dueToday, Today));
    }

    [Fact]
    [Trait("Requirement", "FR-004")]
    public void OrderByDailyPriority_strictly_orders_Overdue_before_DueTodayReview_before_New_with_deterministic_tie_breakers()
    {
        var candidates = new List<DailyQueueOrderingCandidate>
        {
            // Nhóm New (cấp N5 dễ hơn nhưng khác cấp mục tiêu N4 của người dùng -> đứng sau N4)
            new(KanjiId: 90, KanjiJlptLevel: 5, State: KanjiProgressState.Learning, DueDate: Today, LastReviewedAt: null, IntervalDays: 0, Repetitions: 0, LapseCount: 0),
            // Nhóm DueTodayReview dài hạn (Mastered, Interval = 25 ngày)
            new(KanjiId: 70, KanjiJlptLevel: 4, State: KanjiProgressState.Mastered, DueDate: Today, LastReviewedAt: ReviewedUtc, IntervalDays: 25, Repetitions: 4, LapseCount: 0),
            // Nhóm Overdue vừa bấm Quên hôm nay (DueDate = Today, LapseCount = 2)
            new(KanjiId: 40, KanjiJlptLevel: 4, State: KanjiProgressState.Learning, DueDate: Today, LastReviewedAt: ReviewedUtc, IntervalDays: 1, Repetitions: 0, LapseCount: 2),
            // Nhóm New khớp đúng cấp mục tiêu N4 của người dùng
            new(KanjiId: 80, KanjiJlptLevel: 4, State: KanjiProgressState.Learning, DueDate: Today, LastReviewedAt: null, IntervalDays: 0, Repetitions: 0, LapseCount: 0),
            // Nhóm Overdue trễ 1 ngày, quên ít hơn (LapseCount = 0)
            new(KanjiId: 30, KanjiJlptLevel: 5, State: KanjiProgressState.Review, DueDate: Today.AddDays(-1), LastReviewedAt: ReviewedUtc, IntervalDays: 6, Repetitions: 2, LapseCount: 0),
            // Nhóm DueTodayReview ngắn hạn (Interval = 1 ngày -> ưu tiên ôn trước thẻ 6 ngày & 25 ngày)
            new(KanjiId: 50, KanjiJlptLevel: 5, State: KanjiProgressState.Learning, DueDate: Today, LastReviewedAt: ReviewedUtc, IntervalDays: 1, Repetitions: 1, LapseCount: 0),
            // Nhóm Overdue trễ 5 ngày (lâu nhất -> đứng đầu toàn bộ hàng đợi!)
            new(KanjiId: 10, KanjiJlptLevel: 5, State: KanjiProgressState.Review, DueDate: Today.AddDays(-5), LastReviewedAt: ReviewedUtc, IntervalDays: 6, Repetitions: 2, LapseCount: 0),
            // Nhóm DueTodayReview trung hạn (Interval = 6 ngày)
            new(KanjiId: 60, KanjiJlptLevel: 4, State: KanjiProgressState.Review, DueDate: Today, LastReviewedAt: ReviewedUtc, IntervalDays: 6, Repetitions: 2, LapseCount: 1),
            // Nhóm Overdue trễ 1 ngày nhưng đã quên 3 lần (cùng ngày D-1 thì LapseCount cao hơn lên trước KanjiId 30)
            new(KanjiId: 20, KanjiJlptLevel: 4, State: KanjiProgressState.Learning, DueDate: Today.AddDays(-1), LastReviewedAt: ReviewedUtc, IntervalDays: 1, Repetitions: 0, LapseCount: 3)
        };

        var ordered = DailyQueuePolicy.OrderByDailyPriority(
            candidates,
            c => c,
            todayStudyDate: Today,
            effectiveUserJlptLevel: 4);

        Assert.Equal([10, 20, 30, 40, 50, 60, 70, 80, 90], ordered.Select(c => c.KanjiId));
    }
}
