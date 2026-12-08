using Renmei.Domain.Learning;

namespace Renmei.Domain.Tests.Learning;

public sealed class Sm2SchedulerTests
{
    private static readonly DateOnly Day0 = new(2026, 12, 8);
    private static readonly DateTime UtcT0 = new(2026, 12, 8, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    [Trait("Requirement", "FR-003")]
    public void Evaluate_first_two_recalls_enforce_fixed_1_and_6_day_intervals_regardless_of_rating_3_4_or_5()
    {
        foreach (var rating in new[] { ReviewQuality.ButtonHard, ReviewQuality.ButtonGood, ReviewQuality.ButtonEasy })
        {
            var first = Sm2Scheduler.Evaluate(Sm2StateSnapshot.Initial, rating, Day0);
            Assert.True(first.IsRecall);
            Assert.Equal(1, first.NextRepetitions);
            Assert.Equal(1, first.NextIntervalDays);
            Assert.Equal(Day0.AddDays(1), first.NextDueDate);
            Assert.Equal(KanjiProgressState.Learning, first.NextState);

            var afterFirst = new Sm2StateSnapshot(
                first.NextEaseFactor,
                first.NextIntervalDays,
                first.NextRepetitions,
                first.NextLapseCount,
                first.NextDueDate,
                first.NextState,
                first.IsLeech);

            var second = Sm2Scheduler.Evaluate(afterFirst, rating, Day0.AddDays(1));
            Assert.True(second.IsRecall);
            Assert.Equal(2, second.NextRepetitions);
            Assert.Equal(6, second.NextIntervalDays);
            Assert.Equal(Day0.AddDays(7), second.NextDueDate);
            Assert.Equal(KanjiProgressState.Review, second.NextState);
        }
    }

    [Theory]
    [Trait("Requirement", "FR-003")]
    [InlineData(3, 2.5, 15, 2.36)]
    [InlineData(4, 2.5, 15, 2.5)]
    [InlineData(5, 2.5, 15, 2.6)]
    [InlineData(4, 1.3, 8, 1.3)]
    [InlineData(5, 3.5, 21, 3.6)]
    public void AC01_Review_card_recalled_on_time_multiplies_previous_interval_by_EaseFactor_and_advances_DueDate(
        int rating,
        double currentEase,
        int expectedInterval,
        double expectedNextEase)
    {
        var reviewSnapshot = new Sm2StateSnapshot(
            EaseFactor: currentEase,
            IntervalDays: 6,
            Repetitions: 2,
            LapseCount: 0,
            DueDate: Day0,
            State: KanjiProgressState.Review,
            IsLeech: false);

        var outcome = Sm2Scheduler.Evaluate(reviewSnapshot, rating, Day0);

        Assert.True(outcome.IsRecall);
        Assert.Equal(0, outcome.OverdueDays);
        Assert.Equal(3, outcome.NextRepetitions);
        Assert.Equal(expectedInterval, outcome.NextIntervalDays);
        Assert.Equal(expectedNextEase, outcome.NextEaseFactor);
        Assert.Equal(Day0.AddDays(expectedInterval), outcome.NextDueDate);

        var expectedState = expectedInterval >= ReviewQuality.MasteredMinIntervalDays
            ? KanjiProgressState.Mastered
            : KanjiProgressState.Review;
        Assert.Equal(expectedState, outcome.NextState);
    }

    [Theory]
    [Trait("Requirement", "FR-003")]
    [InlineData(KanjiProgressState.New, 0, 0)]
    [InlineData(KanjiProgressState.Learning, 1, 1)]
    [InlineData(KanjiProgressState.Review, 15, 3)]
    [InlineData(KanjiProgressState.Mastered, 45, 5)]
    public void AC02_Rating_below_3_from_any_state_resets_Repetitions_to_0_Interval_to_1_and_schedules_DueDate_today(
        KanjiProgressState initialState,
        int initialInterval,
        int initialRepetitions)
    {
        for (var forgotRating = 0; forgotRating <= 2; forgotRating++)
        {
            var snapshot = new Sm2StateSnapshot(
                EaseFactor: 2.5,
                IntervalDays: initialInterval,
                Repetitions: initialRepetitions,
                LapseCount: 2,
                DueDate: Day0,
                State: initialState,
                IsLeech: false);

            var outcome = Sm2Scheduler.Evaluate(snapshot, forgotRating, Day0);

            Assert.False(outcome.IsRecall);
            Assert.Equal(0, outcome.NextRepetitions);
            Assert.Equal(1, outcome.NextIntervalDays);
            Assert.Equal(3, outcome.NextLapseCount);
            Assert.Equal(Day0, outcome.NextDueDate);
            Assert.Equal(KanjiProgressState.Learning, outcome.NextState);
        }
    }

    [Fact]
    [Trait("Requirement", "FR-003")]
    public void AC04_Mastered_requires_both_Repetitions_at_least_3_and_IntervalDays_at_least_21_even_with_minimum_EaseFactor()
    {
        // Với EF tối thiểu 1.3: chuỗi ngày chờ tăng chậm (1 -> 6 -> 8 -> 10 -> 13 -> 17 -> 22)
        // Phải đợi tới lần nhớ liên tiếp thứ 7 (Interval = 22 >= 21) thẻ mới chuyển sang Mastered
        var progress = new UserKanjiProgress(Guid.NewGuid(), kanjiId: 80);

        // Hạ EF xuống đúng 1.3 thông qua 3 lần Quên ban đầu
        progress.RecordReview(Guid.NewGuid(), rating: 0, timeTakenMs: 500, Day0, UtcT0);
        progress.RecordReview(Guid.NewGuid(), rating: 0, timeTakenMs: 500, Day0, UtcT0.AddMinutes(1));
        Assert.Equal(1.3, progress.EaseFactor);

        var expectedIntervals = new[] { 1, 6, 8, 10, 13, 17, 22 };
        var expectedStates = new[]
        {
            KanjiProgressState.Learning,
            KanjiProgressState.Review,
            KanjiProgressState.Review,
            KanjiProgressState.Review,
            KanjiProgressState.Review,
            KanjiProgressState.Review,
            KanjiProgressState.Mastered
        };

        var studyDate = Day0;
        for (var i = 0; i < expectedIntervals.Length; i++)
        {
            progress.RecordReview(Guid.NewGuid(), ReviewQuality.ButtonGood, 800, studyDate, UtcT0.AddDays(i + 1));

            Assert.Equal(i + 1, progress.Repetitions);
            Assert.Equal(expectedIntervals[i], progress.IntervalDays);
            Assert.Equal(expectedStates[i], progress.State);
            Assert.Equal(studyDate.AddDays(expectedIntervals[i]), progress.DueDate);

            studyDate = progress.DueDate!.Value;
        }
    }

    [Fact]
    [Trait("Requirement", "FR-003")]
    public void AC05_Overdue_recall_adds_late_days_N_before_multiplying_EaseFactor_while_early_review_uses_zero_overdue()
    {
        // Thẻ đang ở Review: Interval cũ = 10, EF = 2.5, DueDate = Day0
        var snapshot = new Sm2StateSnapshot(
            EaseFactor: 2.5,
            IntervalDays: 10,
            Repetitions: 2,
            LapseCount: 0,
            DueDate: Day0,
            State: KanjiProgressState.Review,
            IsLeech: false);

        // 1. Ôn trễ N = 4 ngày -> Interval mới = round((10 + 4) * 2.5) = 35
        var lateStudyDate = Day0.AddDays(4);
        var lateOutcome = Sm2Scheduler.Evaluate(snapshot, ReviewQuality.ButtonGood, lateStudyDate);
        Assert.Equal(4, lateOutcome.OverdueDays);
        Assert.Equal(35, lateOutcome.NextIntervalDays);
        Assert.Equal(lateStudyDate.AddDays(35), lateOutcome.NextDueDate);
        Assert.Equal(KanjiProgressState.Mastered, lateOutcome.NextState);

        // 2. Ôn sớm trước hạn 3 ngày -> OverdueDays = 0 (không âm), Interval mới = round((10 + 0) * 2.5) = 25
        var earlyStudyDate = Day0.AddDays(-3);
        var earlyOutcome = Sm2Scheduler.Evaluate(snapshot, ReviewQuality.ButtonGood, earlyStudyDate);
        Assert.Equal(0, earlyOutcome.OverdueDays);
        Assert.Equal(25, earlyOutcome.NextIntervalDays);
        Assert.Equal(earlyStudyDate.AddDays(25), earlyOutcome.NextDueDate);
    }

    [Fact]
    [Trait("Requirement", "FR-003")]
    public void PreviewButtonOutcomes_returns_all_four_UI_button_projections_without_mutating_UserKanjiProgress()
    {
        var progress = new UserKanjiProgress(Guid.NewGuid(), kanjiId: 33);
        progress.RecordReview(Guid.NewGuid(), ReviewQuality.ButtonGood, 900, Day0, UtcT0);
        progress.RecordReview(Guid.NewGuid(), ReviewQuality.ButtonGood, 900, Day0.AddDays(1), UtcT0.AddDays(1));

        var dueDay = progress.DueDate!.Value;
        var beforeSnapshot = progress.ToSnapshot();

        var previews = progress.PreviewButtonOutcomes(dueDay);

        Assert.Equal(4, previews.Count);
        Assert.False(previews[ReviewQuality.ButtonForgot].IsRecall);
        Assert.Equal(1, previews[ReviewQuality.ButtonForgot].NextIntervalDays);
        Assert.Equal(dueDay, previews[ReviewQuality.ButtonForgot].NextDueDate);

        Assert.Equal(2.36, previews[ReviewQuality.ButtonHard].NextEaseFactor);
        Assert.Equal(2.5, previews[ReviewQuality.ButtonGood].NextEaseFactor);
        Assert.Equal(2.6, previews[ReviewQuality.ButtonEasy].NextEaseFactor);
        Assert.Equal(15, previews[ReviewQuality.ButtonGood].NextIntervalDays);

        // Thực thể gốc hoàn toàn không bị thay đổi sau khi gọi Preview
        Assert.Equal(beforeSnapshot, progress.ToSnapshot());
    }

    [Fact]
    [Trait("Requirement", "FR-003")]
    public void Long_streak_of_Easy_recalls_clamps_IntervalDays_at_MaxIntervalDays_and_never_overflows_DateOnly()
    {
        var progress = new UserKanjiProgress(Guid.NewGuid(), kanjiId: 1);
        var studyDate = Day0;

        for (var i = 0; i < 40; i++)
        {
            progress.RecordReview(Guid.NewGuid(), ReviewQuality.ButtonEasy, 500, studyDate, UtcT0.AddDays(i));
            Assert.InRange(progress.IntervalDays, 1, ReviewQuality.MaxIntervalDays);
            Assert.NotNull(progress.DueDate);
            studyDate = progress.DueDate.Value;
        }

        Assert.Equal(ReviewQuality.MaxIntervalDays, progress.IntervalDays);

        // Ngay cả khi ngày học sát DateOnly.MaxValue cũng không ném ArgumentOutOfRangeException
        var nearMaxDay = DateOnly.MaxValue.AddDays(-5);
        var clamped = Sm2Scheduler.Evaluate(progress.ToSnapshot(), ReviewQuality.ButtonGood, nearMaxDay);
        Assert.Equal(DateOnly.MaxValue, clamped.NextDueDate);
    }

    [Fact]
    [Trait("Requirement", "FR-003")]
    [Trait("Requirement", "FR-004")]
    public void StudyDateResolver_and_timezone_RecordReview_handle_midnight_boundary_in_Asia_Ho_Chi_Minh_and_fallback_to_UTC()
    {
        // 16:59:59 UTC ngày 07/12/2026 = 23:59:59 giờ Việt Nam (UTC+7) -> vẫn thuộc ngày 07/12/2026
        var beforeMidnightVnUtc = new DateTime(2026, 12, 7, 16, 59, 59, DateTimeKind.Utc);
        // 17:00:01 UTC ngày 07/12/2026 = 00:00:01 giờ Việt Nam (UTC+7) -> đã bước sang ngày 08/12/2026
        var afterMidnightVnUtc = new DateTime(2026, 12, 7, 17, 0, 1, DateTimeKind.Utc);

        Assert.Equal(new DateOnly(2026, 12, 7), StudyDateResolver.ResolveStudyDate(beforeMidnightVnUtc, "Asia/Ho_Chi_Minh"));
        Assert.Equal(new DateOnly(2026, 12, 8), StudyDateResolver.ResolveStudyDate(afterMidnightVnUtc, "Asia/Ho_Chi_Minh"));

        // Múi giờ rỗng hoặc không tồn tại tự động fallback an toàn về UTC
        Assert.Equal(new DateOnly(2026, 12, 7), StudyDateResolver.ResolveStudyDate(afterMidnightVnUtc, null));
        Assert.Equal(new DateOnly(2026, 12, 7), StudyDateResolver.ResolveStudyDate(afterMidnightVnUtc, "Invalid/Timezone_Id"));

        var cardBefore = new UserKanjiProgress(Guid.NewGuid(), kanjiId: 1);
        cardBefore.RecordReview(Guid.NewGuid(), ReviewQuality.ButtonGood, 900, beforeMidnightVnUtc, "Asia/Ho_Chi_Minh");
        Assert.Equal(new DateOnly(2026, 12, 8), cardBefore.DueDate);

        var cardAfter = new UserKanjiProgress(Guid.NewGuid(), kanjiId: 2);
        cardAfter.RecordReview(Guid.NewGuid(), ReviewQuality.ButtonGood, 900, afterMidnightVnUtc, "Asia/Ho_Chi_Minh");
        Assert.Equal(new DateOnly(2026, 12, 9), cardAfter.DueDate);
    }

    [Fact]
    [Trait("Requirement", "FR-003")]
    public void Sm2Scheduler_validates_snapshot_and_parameter_invariants()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            Sm2Scheduler.CalculateRecallIntervalDays(0, 0, 0, 2.5));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            Sm2Scheduler.CalculateRecallIntervalDays(3, -1, 0, 2.5));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            Sm2Scheduler.CalculateRecallIntervalDays(3, 6, -1, 2.5));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            Sm2Scheduler.CalculateRecallIntervalDays(3, 6, 0, 1.2));

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            Sm2Scheduler.Evaluate(Sm2StateSnapshot.Initial with { EaseFactor = 1.1 }, 4, Day0));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            Sm2Scheduler.Evaluate(Sm2StateSnapshot.Initial with { IntervalDays = -1 }, 4, Day0));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            Sm2Scheduler.Evaluate(Sm2StateSnapshot.Initial with { Repetitions = -1 }, 4, Day0));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            Sm2Scheduler.Evaluate(Sm2StateSnapshot.Initial with { LapseCount = -1 }, 4, Day0));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            Sm2Scheduler.Evaluate(Sm2StateSnapshot.Initial, 9, Day0));
    }
}
