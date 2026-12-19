using Renmei.Domain.Learning;

namespace Renmei.Domain.Tests.Learning;

public sealed class LearningStatsCalculatorTests
{
    private static readonly DateOnly StudyDate = new(2026, 12, 19);
    private static readonly DateTime ReviewedUtc = new(2026, 12, 19, 8, 0, 0, DateTimeKind.Utc);

    [Fact]
    [Trait("Requirement", "FR-004")]
    public void CalculateRecallRate_handles_zero_reviews_partial_recall_full_recall_and_invalid_inputs()
    {
        Assert.Equal(0.0, LearningStatsCalculator.CalculateRecallRate(0, 0));
        Assert.Equal(0.0, LearningStatsCalculator.CalculateRecallRate(0, 5));
        Assert.Equal(1.0, LearningStatsCalculator.CalculateRecallRate(8, 8));
        Assert.Equal(0.75, LearningStatsCalculator.CalculateRecallRate(3, 4));
        Assert.Equal(0.6667, LearningStatsCalculator.CalculateRecallRate(2, 3));

        Assert.Throws<ArgumentOutOfRangeException>(() => LearningStatsCalculator.CalculateRecallRate(-1, 5));
        Assert.Throws<ArgumentOutOfRangeException>(() => LearningStatsCalculator.CalculateRecallRate(0, -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => LearningStatsCalculator.CalculateRecallRate(6, 5));
    }

    [Fact]
    [Trait("Requirement", "FR-004")]
    public void IsKanjiLearned_excludes_unstarted_New_and_untouched_auto_queued_cards_while_counting_reviewed_cards_including_Forgot()
    {
        var userId = Guid.NewGuid();

        var unstarted = new UserKanjiProgress(userId, kanjiId: 1);
        Assert.False(LearningStatsCalculator.IsKanjiLearned(unstarted));

        // Thẻ vừa được DailyQueueService nạp tự động vào hàng đợi nhưng chưa từng chấm điểm -> không đếm ảo là đã học
        var untouchedInQueue = new UserKanjiProgress(userId, kanjiId: 2);
        untouchedInQueue.StartLearning(StudyDate);
        Assert.False(LearningStatsCalculator.IsKanjiLearned(untouchedInQueue));

        // Thẻ đã học lần đầu nhưng bấm "Quên" -> đã tiếp xúc và hoàn thành lượt học nên tính vào Learned (nhưng chưa Mastered)
        var reviewedForgot = new UserKanjiProgress(userId, kanjiId: 3);
        reviewedForgot.RecordReview(Guid.NewGuid(), ReviewQuality.ButtonForgot, 1200, StudyDate, ReviewedUtc);
        Assert.True(LearningStatsCalculator.IsKanjiLearned(reviewedForgot));
        Assert.False(LearningStatsCalculator.IsKanjiMastered(reviewedForgot.State));

        // Thẻ đã đạt Mastered -> vừa Learned vừa Mastered
        Assert.True(LearningStatsCalculator.IsKanjiLearned(KanjiProgressState.Mastered, ReviewedUtc, repetitions: 4, lapseCount: 0));
        Assert.True(LearningStatsCalculator.IsKanjiMastered(KanjiProgressState.Mastered));
    }

    [Fact]
    [Trait("Requirement", "FR-004")]
    public void BuildLevelBreakdown_returns_N5_to_N1_order_and_enforces_Mastered_le_Learned_le_Total()
    {
        var publishedTotals = new Dictionary<int, int>
        {
            [5] = 80,
            [4] = 170,
            [3] = 370
        };

        var progress = new List<KanjiProgressLevelSnapshot>
        {
            // N5: 1 Mastered + 1 Review + 1 Learning đã ôn + 1 Learning chưa chạm (không đếm) => Learned = 3, Mastered = 1
            new(JlptLevel: 5, State: KanjiProgressState.Mastered, LastReviewedAt: ReviewedUtc, Repetitions: 4, LapseCount: 0),
            new(JlptLevel: 5, State: KanjiProgressState.Review, LastReviewedAt: ReviewedUtc, Repetitions: 2, LapseCount: 0),
            new(JlptLevel: 5, State: KanjiProgressState.Learning, LastReviewedAt: ReviewedUtc, Repetitions: 0, LapseCount: 1),
            new(JlptLevel: 5, State: KanjiProgressState.Learning, LastReviewedAt: null, Repetitions: 0, LapseCount: 0),
            // N4: 1 Review => Learned = 1, Mastered = 0
            new(JlptLevel: 4, State: KanjiProgressState.Review, LastReviewedAt: ReviewedUtc, Repetitions: 2, LapseCount: 0)
        };

        var breakdown = LearningStatsCalculator.BuildLevelBreakdown(publishedTotals, progress);

        Assert.Equal([5, 4, 3, 2, 1], breakdown.Select(x => x.Level));
        Assert.Equal(new LevelProgressSummary(5, Learned: 3, Mastered: 1, Total: 80), breakdown[0]);
        Assert.Equal(new LevelProgressSummary(4, Learned: 1, Mastered: 0, Total: 170), breakdown[1]);
        Assert.Equal(new LevelProgressSummary(3, Learned: 0, Mastered: 0, Total: 370), breakdown[2]);
        Assert.Equal(new LevelProgressSummary(2, Learned: 0, Mastered: 0, Total: 0), breakdown[3]);
        Assert.Equal(new LevelProgressSummary(1, Learned: 0, Mastered: 0, Total: 0), breakdown[4]);
    }
}
