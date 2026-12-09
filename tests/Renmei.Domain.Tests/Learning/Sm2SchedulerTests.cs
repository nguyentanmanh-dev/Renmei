using Renmei.Domain.Learning;

namespace Renmei.Domain.Tests.Learning;

/// <summary>
/// Bộ kiểm thử đơn vị toàn diện cho thuật toán lặp lại ngắt quãng SM-2 trong tầng Domain (16 ca: CA-01 .. CA-16),
/// bao phủ đầy đủ 4 nút đánh giá UI (Quên = 1, Khó = 3, Nhớ = 4, Dễ = 5) và toàn bộ điều kiện biên theo FR-003, ADR-005, ADR-007.
/// </summary>
public sealed class Sm2SchedulerTests
{
    private static readonly DateOnly Day0 = new(2026, 12, 8);
    private static readonly DateTime UtcT0 = new(2026, 12, 8, 12, 0, 0, DateTimeKind.Utc);

    // =========================================================================
    // NHÓM 1: 4 NÚT ĐÁNH GIÁ GIAO DIỆN (QUÊN = 1, KHÓ = 3, NHỚ = 4, DỄ = 5)
    // =========================================================================

    /// <summary>
    /// CA-01 (Nút Quên — ButtonForgot = 1):
    /// Bấm "Quên" giảm EaseFactor đi 0.54 (2.50 -> 1.96), reset Repetitions = 0, IntervalDays = 1,
    /// tăng LapseCount, đưa thẻ về trạng thái Learning với DueDate ngay trong ngày học (FR-003 AC-02, AC-03).
    /// </summary>
    [Fact]
    [Trait("Requirement", "FR-003")]
    [Trait("Case", "CA-01")]
    public void CA01_ButtonForgot_drops_EaseFactor_by_0_54_resets_interval_to_1_and_returns_card_to_same_day_queue()
    {
        var progress = new UserKanjiProgress(Guid.NewGuid(), kanjiId: 101);
        progress.RecordReview(Guid.NewGuid(), ReviewQuality.ButtonGood, 900, Day0, UtcT0);
        progress.RecordReview(Guid.NewGuid(), ReviewQuality.ButtonGood, 850, Day0.AddDays(1), UtcT0.AddDays(1));
        progress.RecordReview(Guid.NewGuid(), ReviewQuality.ButtonGood, 800, Day0.AddDays(7), UtcT0.AddDays(7));

        Assert.Equal(KanjiProgressState.Review, progress.State);
        Assert.Equal(15, progress.IntervalDays);
        Assert.Equal(3, progress.Repetitions);
        Assert.Equal(2.5, progress.EaseFactor);

        var forgotDay = Day0.AddDays(22);
        var eventId = Guid.NewGuid();
        var log = progress.RecordReview(eventId, ReviewQuality.ButtonForgot, 2400, forgotDay, UtcT0.AddDays(22));

        Assert.Equal(1.96, progress.EaseFactor);
        Assert.Equal(0, progress.Repetitions);
        Assert.Equal(1, progress.IntervalDays);
        Assert.Equal(1, progress.LapseCount);
        Assert.Equal(KanjiProgressState.Learning, progress.State);
        Assert.Equal(forgotDay, progress.DueDate);
        Assert.True(progress.IsDueOnOrBefore(forgotDay));
        Assert.False(progress.IsLeech);

        Assert.Equal(eventId, log.ClientEventId);
        Assert.Equal(ReviewQuality.ButtonForgot, log.Rating);
        Assert.Equal(2.5, log.PrevEase);
        Assert.Equal(1.96, log.NewEase);
        Assert.Equal(15, log.PrevInterval);
        Assert.Equal(1, log.NewInterval);
        Assert.Equal(2400, log.TimeTakenMs);
    }

    /// <summary>
    /// CA-02 (Nút Khó — ButtonHard = 3):
    /// Bấm "Khó" vẫn tính là Nhớ (IsRecall = true, không tăng LapseCount), nhưng giảm EaseFactor đi 0.14 mỗi lượt
    /// (2.50 -> 2.36 -> 2.22 -> 2.08 -> 1.94 -> 1.80), làm khoảng cách ngày tăng thận trọng (1 -> 6 -> 13 -> 27 -> 52).
    /// </summary>
    [Fact]
    [Trait("Requirement", "FR-003")]
    [Trait("Case", "CA-02")]
    public void CA02_ButtonHard_counts_as_recall_while_reducing_EaseFactor_by_0_14_and_growing_intervals_conservatively()
    {
        var progress = new UserKanjiProgress(Guid.NewGuid(), kanjiId: 102);
        var expectedIntervals = new[] { 1, 6, 13, 27, 52 };
        var expectedEases = new[] { 2.36, 2.22, 2.08, 1.94, 1.80 };
        var expectedStates = new[]
        {
            KanjiProgressState.Learning,
            KanjiProgressState.Review,
            KanjiProgressState.Review,
            KanjiProgressState.Mastered,
            KanjiProgressState.Mastered
        };

        var studyDate = Day0;
        for (var i = 0; i < expectedIntervals.Length; i++)
        {
            progress.RecordReview(Guid.NewGuid(), ReviewQuality.ButtonHard, 1500, studyDate, UtcT0.AddDays(i));

            Assert.Equal(i + 1, progress.Repetitions);
            Assert.Equal(0, progress.LapseCount);
            Assert.Equal(expectedIntervals[i], progress.IntervalDays);
            Assert.Equal(expectedEases[i], progress.EaseFactor);
            Assert.Equal(expectedStates[i], progress.State);
            Assert.Equal(studyDate.AddDays(expectedIntervals[i]), progress.DueDate);

            studyDate = progress.DueDate!.Value;
        }
    }

    /// <summary>
    /// CA-03 (Nút Nhớ — ButtonGood = 4):
    /// Bấm "Nhớ" giữ nguyên EaseFactor bất biến ở 2.50 (delta = 0.00) và tăng khoảng cách ngày chuẩn SM-2
    /// (1 -> 6 -> 15 -> 38 -> 95), đạt trạng thái Mastered ở lượt nhớ thứ 4.
    /// </summary>
    [Fact]
    [Trait("Requirement", "FR-003")]
    [Trait("Case", "CA-03")]
    public void CA03_ButtonGood_preserves_EaseFactor_at_2_50_and_follows_standard_SM2_progression()
    {
        var progress = new UserKanjiProgress(Guid.NewGuid(), kanjiId: 103);
        var expectedIntervals = new[] { 1, 6, 15, 38, 95 };
        var expectedStates = new[]
        {
            KanjiProgressState.Learning,
            KanjiProgressState.Review,
            KanjiProgressState.Review,
            KanjiProgressState.Mastered,
            KanjiProgressState.Mastered
        };

        var studyDate = Day0;
        for (var i = 0; i < expectedIntervals.Length; i++)
        {
            progress.RecordReview(Guid.NewGuid(), ReviewQuality.ButtonGood, 900, studyDate, UtcT0.AddDays(i));

            Assert.Equal(i + 1, progress.Repetitions);
            Assert.Equal(0, progress.LapseCount);
            Assert.Equal(2.5, progress.EaseFactor);
            Assert.Equal(expectedIntervals[i], progress.IntervalDays);
            Assert.Equal(expectedStates[i], progress.State);
            Assert.Equal(studyDate.AddDays(expectedIntervals[i]), progress.DueDate);

            studyDate = progress.DueDate!.Value;
        }
    }

    /// <summary>
    /// CA-04 (Nút Dễ — ButtonEasy = 5):
    /// Bấm "Dễ" giữ bước khởi động cố định 1 và 6 ngày ở 2 lần đầu nhưng cộng +0.10 vào EaseFactor mỗi lượt
    /// (2.50 -> 2.60 -> 2.70 -> 2.80 -> 2.90 -> 3.00), giúp giãn nhanh khoảng cách ngày (1 -> 6 -> 16 -> 45 -> 131).
    /// </summary>
    [Fact]
    [Trait("Requirement", "FR-003")]
    [Trait("Case", "CA-04")]
    public void CA04_ButtonEasy_increases_EaseFactor_by_0_10_per_review_and_accelerates_interval_growth()
    {
        var progress = new UserKanjiProgress(Guid.NewGuid(), kanjiId: 104);
        var expectedIntervals = new[] { 1, 6, 16, 45, 131 };
        var expectedEases = new[] { 2.60, 2.70, 2.80, 2.90, 3.00 };
        var expectedStates = new[]
        {
            KanjiProgressState.Learning,
            KanjiProgressState.Review,
            KanjiProgressState.Review,
            KanjiProgressState.Mastered,
            KanjiProgressState.Mastered
        };

        var studyDate = Day0;
        for (var i = 0; i < expectedIntervals.Length; i++)
        {
            progress.RecordReview(Guid.NewGuid(), ReviewQuality.ButtonEasy, 500, studyDate, UtcT0.AddDays(i));

            Assert.Equal(i + 1, progress.Repetitions);
            Assert.Equal(0, progress.LapseCount);
            Assert.Equal(expectedEases[i], progress.EaseFactor);
            Assert.Equal(expectedIntervals[i], progress.IntervalDays);
            Assert.Equal(expectedStates[i], progress.State);
            Assert.Equal(studyDate.AddDays(expectedIntervals[i]), progress.DueDate);

            studyDate = progress.DueDate!.Value;
        }
    }

    /// <summary>
    /// CA-05 (Đối chiếu trực tiếp 4 nút bấm UI trên cùng một thẻ Review & Preview bất biến):
    /// Từ cùng một trạng thái Review (EF = 2.50, Interval = 10, Repetitions = 2), kiểm chứng sự phân nhánh đơn điệu
    /// của 4 nút Quên (1) &lt; Khó (3) &lt; Nhớ (4) &lt; Dễ (5) trên EaseFactor, DueDate và khoảng cách ngày ở lượt kế tiếp,
    /// đồng thời đảm bảo PreviewButtonOutcomes không làm biến đổi thực thể gốc.
    /// </summary>
    [Fact]
    [Trait("Requirement", "FR-003")]
    [Trait("Case", "CA-05")]
    public void CA05_Comparing_all_four_UI_buttons_from_identical_Review_card_produces_monotonic_divergence_and_non_mutating_preview()
    {
        var progress = new UserKanjiProgress(Guid.NewGuid(), kanjiId: 105);
        progress.RecordReview(Guid.NewGuid(), ReviewQuality.ButtonGood, 900, Day0, UtcT0);
        progress.RecordReview(Guid.NewGuid(), ReviewQuality.ButtonGood, 900, Day0.AddDays(1), UtcT0.AddDays(1));

        var dueDay = progress.DueDate!.Value;
        var beforeSnapshot = progress.ToSnapshot();

        var previews = progress.PreviewButtonOutcomes(dueDay);
        Assert.Equal(4, previews.Count);
        Assert.Equal(beforeSnapshot, progress.ToSnapshot());

        var forgot = previews[ReviewQuality.ButtonForgot];
        var hard = previews[ReviewQuality.ButtonHard];
        var good = previews[ReviewQuality.ButtonGood];
        var easy = previews[ReviewQuality.ButtonEasy];

        // Kiểm chứng thứ tự đơn điệu của EaseFactor mới: 1.96 < 2.36 < 2.50 < 2.60
        Assert.Equal(1.96, forgot.NextEaseFactor);
        Assert.Equal(2.36, hard.NextEaseFactor);
        Assert.Equal(2.50, good.NextEaseFactor);
        Assert.Equal(2.60, easy.NextEaseFactor);

        // Nút Quên reset ngay trong ngày; 3 nút Nhớ nhân prevEase (6 * 2.5 = 15) ở lượt 3 rồi phân tách mạnh ở lượt 4
        Assert.False(forgot.IsRecall);
        Assert.Equal(1, forgot.NextIntervalDays);
        Assert.Equal(dueDay, forgot.NextDueDate);

        Assert.Equal(15, hard.NextIntervalDays);
        Assert.Equal(15, good.NextIntervalDays);
        Assert.Equal(15, easy.NextIntervalDays);

        var nextAfterHard = Sm2Scheduler.Evaluate(
            new Sm2StateSnapshot(hard.NextEaseFactor, hard.NextIntervalDays, hard.NextRepetitions, 0, hard.NextDueDate, hard.NextState, false),
            ReviewQuality.ButtonGood,
            hard.NextDueDate);
        var nextAfterGood = Sm2Scheduler.Evaluate(
            new Sm2StateSnapshot(good.NextEaseFactor, good.NextIntervalDays, good.NextRepetitions, 0, good.NextDueDate, good.NextState, false),
            ReviewQuality.ButtonGood,
            good.NextDueDate);
        var nextAfterEasy = Sm2Scheduler.Evaluate(
            new Sm2StateSnapshot(easy.NextEaseFactor, easy.NextIntervalDays, easy.NextRepetitions, 0, easy.NextDueDate, easy.NextState, false),
            ReviewQuality.ButtonGood,
            easy.NextDueDate);

        // Lượt 4: round(15 * 2.36) = 35 < round(15 * 2.50) = 38 < round(15 * 2.60) = 39
        Assert.Equal(35, nextAfterHard.NextIntervalDays);
        Assert.Equal(38, nextAfterGood.NextIntervalDays);
        Assert.Equal(39, nextAfterEasy.NextIntervalDays);
    }

    // =========================================================================
    // NHÓM 2: CÁC CA KIỂM THỬ ĐIỀU KIỆN BIÊN (CA-06 .. CA-16)
    // =========================================================================

    /// <summary>
    /// CA-06 (Biên ngưỡng Nhớ / Quên rating = 2 so với rating = 3 từ mọi trạng thái):
    /// Kiểm chứng ranh giới sắc nét tại RecallThreshold = 3: mọi mức 0..2 đều reset thẻ về Learning + DueDate hôm nay,
    /// trong khi đúng mức biên 3 (ButtonHard) giữ chuỗi nhớ và lùi DueDate theo Interval mới.
    /// </summary>
    [Theory]
    [Trait("Requirement", "FR-003")]
    [Trait("Case", "CA-06")]
    [InlineData(KanjiProgressState.New, 0, 0, 1)]
    [InlineData(KanjiProgressState.Learning, 1, 1, 6)]
    [InlineData(KanjiProgressState.Review, 10, 2, 25)]
    [InlineData(KanjiProgressState.Mastered, 40, 5, 100)]
    public void CA06_RecallThreshold_boundary_rating_2_resets_from_any_state_whereas_rating_3_advances_schedule(
        KanjiProgressState initialState,
        int initialInterval,
        int initialRepetitions,
        int expectedIntervalAtRating3)
    {
        var snapshot = new Sm2StateSnapshot(
            EaseFactor: 2.5,
            IntervalDays: initialInterval,
            Repetitions: initialRepetitions,
            LapseCount: 2,
            DueDate: initialState == KanjiProgressState.New ? null : Day0,
            State: initialState,
            IsLeech: false);

        // Mọi mức < 3 (0, 1, 2 — đặc biệt sát biên rating = 2) đều coi là Quên
        for (var forgotRating = 0; forgotRating <= 2; forgotRating++)
        {
            var forgotOutcome = Sm2Scheduler.Evaluate(snapshot, forgotRating, Day0);
            Assert.False(forgotOutcome.IsRecall);
            Assert.Equal(0, forgotOutcome.NextRepetitions);
            Assert.Equal(1, forgotOutcome.NextIntervalDays);
            Assert.Equal(3, forgotOutcome.NextLapseCount);
            Assert.Equal(Day0, forgotOutcome.NextDueDate);
            Assert.Equal(KanjiProgressState.Learning, forgotOutcome.NextState);
        }

        // Riêng tại biên rating = 2: EaseFactor giảm đúng 0.32 (2.50 -> 2.18)
        var boundaryForgot2 = Sm2Scheduler.Evaluate(snapshot, rating: 2, Day0);
        Assert.Equal(2.18, boundaryForgot2.NextEaseFactor);

        // Bước qua biên rating = 3 (ButtonHard): lập tức coi là Nhớ, không tăng LapseCount
        var boundaryRecall3 = Sm2Scheduler.Evaluate(snapshot, ReviewQuality.ButtonHard, Day0);
        Assert.True(boundaryRecall3.IsRecall);
        Assert.Equal(2.36, boundaryRecall3.NextEaseFactor);
        Assert.Equal(initialRepetitions + 1, boundaryRecall3.NextRepetitions);
        Assert.Equal(expectedIntervalAtRating3, boundaryRecall3.NextIntervalDays);
        Assert.Equal(2, boundaryRecall3.NextLapseCount);
        Assert.Equal(Day0.AddDays(expectedIntervalAtRating3), boundaryRecall3.NextDueDate);
    }

    /// <summary>
    /// CA-07 (Biên sàn EaseFactor = 1.30 và khả năng phục hồi khỏi sàn):
    /// Kiểm tra chạm đúng sàn 1.30 (1.44 + Khó -> 1.30; 1.84 + Quên -> 1.30), kẹp chống tụt dưới 1.30
    /// (1.43 + Khó -> 1.30; 1.30 + rating 0 -> 1.30) và phục hồi lên 1.40 khi bấm Dễ (5).
    /// </summary>
    [Theory]
    [Trait("Requirement", "FR-003")]
    [Trait("Case", "CA-07")]
    [InlineData(1.44, ReviewQuality.ButtonHard, 1.30)]   // Chạm đúng sàn 1.30 không dư
    [InlineData(1.43, ReviewQuality.ButtonHard, 1.30)]   // Vượt sàn 0.01 -> bị kẹp tại 1.30
    [InlineData(1.84, ReviewQuality.ButtonForgot, 1.30)] // Chạm đúng sàn khi bấm Quên (-0.54)
    [InlineData(1.83, ReviewQuality.ButtonForgot, 1.30)] // Vượt sàn 0.01 khi bấm Quên -> kẹp tại 1.30
    [InlineData(1.30, 0, 1.30)]                          // Đang ở sàn bấm mức thấp nhất (0) vẫn giữ 1.30
    [InlineData(1.30, ReviewQuality.ButtonGood, 1.30)]   // Đang ở sàn bấm Nhớ (4) giữ nguyên 1.30
    [InlineData(1.30, ReviewQuality.ButtonEasy, 1.40)]   // Đang ở sàn bấm Dễ (5) phục hồi lên 1.40
    public void CA07_EaseFactor_floor_boundary_clamps_at_1_30_and_recovers_on_ButtonEasy(
        double currentEase,
        int rating,
        double expectedNextEase)
    {
        var snapshot = new Sm2StateSnapshot(
            EaseFactor: currentEase,
            IntervalDays: 6,
            Repetitions: 2,
            LapseCount: 3,
            DueDate: Day0,
            State: KanjiProgressState.Review,
            IsLeech: false);

        var outcome = Sm2Scheduler.Evaluate(snapshot, rating, Day0);

        Assert.Equal(expectedNextEase, outcome.NextEaseFactor);
        Assert.True(outcome.NextEaseFactor >= ReviewQuality.MinEaseFactor);
    }

    /// <summary>
    /// CA-08 (Biên làm tròn số ngày lẻ .5 theo MidpointRounding.AwayFromZero):
    /// Phân biệt rõ làm tròn ra xa số 0 (14.5 -> 15, 13.5 -> 14, 17.5 -> 18) với làm tròn chẵn ToEven,
    /// đồng thời kiểm chứng sát dưới .5 (14.4 -> 14, 13.44 -> 13) và sát trên .5 (13.56 -> 14).
    /// </summary>
    [Theory]
    [Trait("Requirement", "FR-003")]
    [Trait("Case", "CA-08")]
    [InlineData(10, 0, 1.44, 14)] // 10 * 1.44 = 14.40 -> 14
    [InlineData(10, 0, 1.45, 15)] // 10 * 1.45 = 14.50 -> 15 (AwayFromZero khác với ToEven = 14)
    [InlineData(10, 0, 1.35, 14)] // 10 * 1.35 = 13.50 -> 14
    [InlineData(6, 0, 2.24, 13)]  // 6 * 2.24  = 13.44 -> 13
    [InlineData(6, 0, 2.25, 14)]  // 6 * 2.25  = 13.50 -> 14
    [InlineData(6, 0, 2.26, 14)]  // 6 * 2.26  = 13.56 -> 14
    [InlineData(6, 1, 2.50, 18)]  // (6 + 1) * 2.50 = 17.50 -> 18
    public void CA08_Fractional_interval_rounding_uses_MidpointRounding_AwayFromZero_at_half_day_boundaries(
        int previousInterval,
        int overdueDays,
        double previousEase,
        int expectedNextInterval)
    {
        var snapshot = new Sm2StateSnapshot(
            EaseFactor: previousEase,
            IntervalDays: previousInterval,
            Repetitions: 2,
            LapseCount: 0,
            DueDate: Day0,
            State: KanjiProgressState.Review,
            IsLeech: false);

        var outcome = Sm2Scheduler.Evaluate(snapshot, ReviewQuality.ButtonGood, Day0.AddDays(overdueDays));

        Assert.Equal(overdueDays, outcome.OverdueDays);
        Assert.Equal(expectedNextInterval, outcome.NextIntervalDays);
    }

    /// <summary>
    /// CA-09 (Biên kép trạng thái Mastered — FR-003 AC-04: Repetitions &gt;= 3 VÀ IntervalDays &gt;= 21):
    /// - Đủ Repetitions = 3 nhưng IntervalDays = 20 (thiếu đúng 1 ngày) -> vẫn là Review.
    /// - Đủ Repetitions = 3 và IntervalDays = 21 (chạm đúng biên 21 ngày) -> lên Mastered.
    /// - Đủ IntervalDays = 25 nhưng Repetitions = 2 (thiếu 1 lượt nhớ) -> vẫn là Review.
    /// - Chuỗi EF sàn 1.30 phải tới đúng lượt nhớ thứ 7 (Interval = 22 &gt;= 21) mới lên Mastered.
    /// </summary>
    [Fact]
    [Trait("Requirement", "FR-003")]
    [Trait("Case", "CA-09")]
    public void CA09_Mastered_dual_boundary_requires_both_Repetitions_at_least_3_and_IntervalDays_at_least_21()
    {
        // Biên dưới 1 ngày: Repetitions = 3 nhưng Interval = 8 * 2.5 = 20 (< 21) -> vẫn giữ Review
        var twentyDaySnapshot = new Sm2StateSnapshot(2.5, IntervalDays: 8, Repetitions: 2, LapseCount: 0, Day0, KanjiProgressState.Review, false);
        var twentyDayOutcome = Sm2Scheduler.Evaluate(twentyDaySnapshot, ReviewQuality.ButtonGood, Day0);
        Assert.Equal(3, twentyDayOutcome.NextRepetitions);
        Assert.Equal(20, twentyDayOutcome.NextIntervalDays);
        Assert.Equal(KanjiProgressState.Review, twentyDayOutcome.NextState);

        // Chạm đúng biên dưới Mastered: Repetitions = 3 và Interval = 6 * 3.5 = 21 -> chuyển sang Mastered
        var twentyOneDaySnapshot = new Sm2StateSnapshot(3.5, IntervalDays: 6, Repetitions: 2, LapseCount: 0, Day0, KanjiProgressState.Review, false);
        var twentyOneDayOutcome = Sm2Scheduler.Evaluate(twentyOneDaySnapshot, ReviewQuality.ButtonGood, Day0);
        Assert.Equal(3, twentyOneDayOutcome.NextRepetitions);
        Assert.Equal(21, twentyOneDayOutcome.NextIntervalDays);
        Assert.Equal(KanjiProgressState.Mastered, twentyOneDayOutcome.NextState);

        // Đủ Interval >= 21 nhưng Repetitions = 2 (< 3) -> không được lên Mastered
        Assert.Equal(KanjiProgressState.Review, Sm2Scheduler.ResolveRecallState(nextRepetitions: 2, nextIntervalDays: 21));
        Assert.Equal(KanjiProgressState.Review, Sm2Scheduler.ResolveRecallState(nextRepetitions: 2, nextIntervalDays: 30));

        // Với EF tối thiểu 1.30: chuỗi ngày chờ (1 -> 6 -> 8 -> 10 -> 13 -> 17 -> 22) chỉ lên Mastered ở lần nhớ thứ 7
        var progress = new UserKanjiProgress(Guid.NewGuid(), kanjiId: 80);
        progress.RecordReview(Guid.NewGuid(), rating: 0, timeTakenMs: 500, Day0, UtcT0);
        progress.RecordReview(Guid.NewGuid(), rating: 0, timeTakenMs: 500, Day0, UtcT0.AddMinutes(1));
        Assert.Equal(1.3, progress.EaseFactor);

        var expectedIntervals = new[] { 1, 6, 8, 10, 13, 17, 22 };
        var studyDate = Day0;
        for (var i = 0; i < expectedIntervals.Length; i++)
        {
            progress.RecordReview(Guid.NewGuid(), ReviewQuality.ButtonGood, 800, studyDate, UtcT0.AddDays(i + 1));
            var expectedState = i == 0
                ? KanjiProgressState.Learning
                : expectedIntervals[i] >= 21
                    ? KanjiProgressState.Mastered
                    : KanjiProgressState.Review;

            Assert.Equal(expectedIntervals[i], progress.IntervalDays);
            Assert.Equal(expectedState, progress.State);
            studyDate = progress.DueDate!.Value;
        }
    }

    /// <summary>
    /// CA-10 (Biên tụt hạng từ Mastered khi bấm Quên và lộ trình học lại):
    /// Thẻ đã đạt Mastered (Interval = 45, Repetitions = 5) khi bấm Quên (1) phải hạ ngay về Learning,
    /// DueDate trong ngày, và ở lần nhớ thứ 3 tiếp theo (Interval = round(6 * 1.96) = 12 &lt; 21) vẫn ở Review,
    /// chỉ đạt lại Mastered ở lần nhớ thứ 4 (Interval = round(12 * 1.96) = 24 &gt;= 21).
    /// </summary>
    [Fact]
    [Trait("Requirement", "FR-003")]
    [Trait("Case", "CA-10")]
    public void CA10_Mastered_card_demotes_to_Learning_on_ButtonForgot_and_must_rebuild_streak_and_interval_to_regain_Mastered()
    {
        var progress = new UserKanjiProgress(Guid.NewGuid(), kanjiId: 110);
        var studyDate = Day0;

        // Đưa thẻ lên Mastered (1 -> 6 -> 15 -> 38)
        for (var i = 0; i < 4; i++)
        {
            progress.RecordReview(Guid.NewGuid(), ReviewQuality.ButtonGood, 800, studyDate, UtcT0.AddDays(i));
            studyDate = progress.DueDate!.Value;
        }

        Assert.Equal(KanjiProgressState.Mastered, progress.State);
        Assert.Equal(38, progress.IntervalDays);

        // Bấm Quên trên thẻ Mastered -> hạ ngay xuống Learning, EF = 1.96, DueDate = studyDate
        progress.RecordReview(Guid.NewGuid(), ReviewQuality.ButtonForgot, 2100, studyDate, UtcT0.AddDays(40));
        Assert.Equal(KanjiProgressState.Learning, progress.State);
        Assert.Equal(0, progress.Repetitions);
        Assert.Equal(1, progress.IntervalDays);
        Assert.Equal(1.96, progress.EaseFactor);
        Assert.Equal(studyDate, progress.DueDate);

        // Học lại 4 lần liên tiếp với Nhớ (4): 1 (Learning) -> 6 (Review) -> 12 (Review, < 21!) -> 24 (Mastered)
        var relearnIntervals = new[] { 1, 6, 12, 24 };
        var relearnStates = new[]
        {
            KanjiProgressState.Learning,
            KanjiProgressState.Review,
            KanjiProgressState.Review,
            KanjiProgressState.Mastered
        };

        for (var i = 0; i < relearnIntervals.Length; i++)
        {
            progress.RecordReview(Guid.NewGuid(), ReviewQuality.ButtonGood, 900, studyDate, UtcT0.AddDays(41 + i));
            Assert.Equal(relearnIntervals[i], progress.IntervalDays);
            Assert.Equal(relearnStates[i], progress.State);
            studyDate = progress.DueDate!.Value;
        }
    }

    /// <summary>
    /// CA-11 (Biên ôn trễ N ngày FR-003 AC-05, ôn sớm trước hạn và bước khởi động 1-6 ngày khi trễ hạn):
    /// - Thẻ Review (Interval = 10, EF = 2.5): N = 0 -> 25; N = 1 -> 28; N = 30 -> 100; ôn sớm -3 ngày -> OverdueDays = 0 -> 25.
    /// - Thẻ mới/Learning ở 2 lần nhớ đầu (Repetitions 0 -> 1 và 1 -> 2): dù ôn trễ 10 ngày vẫn giữ cố định 1 và 6 ngày.
    /// </summary>
    [Fact]
    [Trait("Requirement", "FR-003")]
    [Trait("Case", "CA-11")]
    public void CA11_Overdue_and_early_review_boundaries_apply_late_bonus_only_from_third_recall_onward()
    {
        var reviewSnapshot = new Sm2StateSnapshot(
            EaseFactor: 2.5,
            IntervalDays: 10,
            Repetitions: 2,
            LapseCount: 0,
            DueDate: Day0,
            State: KanjiProgressState.Review,
            IsLeech: false);

        // N = 0 (đúng hạn)
        var onTime = Sm2Scheduler.Evaluate(reviewSnapshot, ReviewQuality.ButtonGood, Day0);
        Assert.Equal(0, onTime.OverdueDays);
        Assert.Equal(25, onTime.NextIntervalDays);
        Assert.Equal(Day0.AddDays(25), onTime.NextDueDate);

        // N = 1 (trễ đúng 1 ngày): round((10 + 1) * 2.5) = round(27.5) = 28
        var late1Day = Day0.AddDays(1);
        var late1 = Sm2Scheduler.Evaluate(reviewSnapshot, ReviewQuality.ButtonGood, late1Day);
        Assert.Equal(1, late1.OverdueDays);
        Assert.Equal(28, late1.NextIntervalDays);
        Assert.Equal(late1Day.AddDays(28), late1.NextDueDate);

        // N = 30 (trễ dài ngày): round((10 + 30) * 2.5) = 100
        var late30Day = Day0.AddDays(30);
        var late30 = Sm2Scheduler.Evaluate(reviewSnapshot, ReviewQuality.ButtonGood, late30Day);
        Assert.Equal(30, late30.OverdueDays);
        Assert.Equal(100, late30.NextIntervalDays);
        Assert.Equal(late30Day.AddDays(100), late30.NextDueDate);

        // Ôn sớm trước hạn 3 ngày: OverdueDays không âm (= 0), Interval = round((10 + 0) * 2.5) = 25
        var earlyDay = Day0.AddDays(-3);
        var early = Sm2Scheduler.Evaluate(reviewSnapshot, ReviewQuality.ButtonGood, earlyDay);
        Assert.Equal(0, early.OverdueDays);
        Assert.Equal(25, early.NextIntervalDays);
        Assert.Equal(earlyDay.AddDays(25), early.NextDueDate);

        // Lần nhớ thứ 2 bị trễ 10 ngày (Repetitions = 1 -> 2): vẫn giữ bước cố định 6 ngày của SM-2
        var learningSnapshot = new Sm2StateSnapshot(2.5, IntervalDays: 1, Repetitions: 1, LapseCount: 0, Day0, KanjiProgressState.Learning, false);
        var lateSecondRecall = Sm2Scheduler.Evaluate(learningSnapshot, ReviewQuality.ButtonGood, Day0.AddDays(10));
        Assert.Equal(10, lateSecondRecall.OverdueDays);
        Assert.Equal(2, lateSecondRecall.NextRepetitions);
        Assert.Equal(6, lateSecondRecall.NextIntervalDays);
    }

    /// <summary>
    /// CA-12 (Biên ngưỡng chữ khó IsLeech tại LapseCount = 7 so với 8 và tính bám dính sau khi nhớ lại):
    /// Quên 7 lần vẫn giữ IsLeech = false; đúng lần Quên thứ 8 (LeechLapseThreshold = 8) bật IsLeech = true
    /// và giữ nguyên cờ IsLeech = true kể cả khi học viên bấm Dễ/Nhớ liên tiếp sau đó.
    /// </summary>
    [Fact]
    [Trait("Requirement", "FR-003")]
    [Trait("Case", "CA-12")]
    public void CA12_Leech_threshold_boundary_flips_at_exact_8th_lapse_and_remains_sticky_after_subsequent_recalls()
    {
        var sixLapses = new Sm2StateSnapshot(1.5, IntervalDays: 1, Repetitions: 0, LapseCount: 6, Day0, KanjiProgressState.Learning, IsLeech: false);

        // Biên dưới ngưỡng: lần quên thứ 7 -> IsLeech vẫn bằng false
        var seventhLapse = Sm2Scheduler.Evaluate(sixLapses, ReviewQuality.ButtonForgot, Day0);
        Assert.Equal(7, seventhLapse.NextLapseCount);
        Assert.False(seventhLapse.IsLeech);

        // Chạm đúng ngưỡng LeechLapseThreshold = 8 -> IsLeech chuyển sang true
        var afterSeventh = new Sm2StateSnapshot(
            seventhLapse.NextEaseFactor,
            seventhLapse.NextIntervalDays,
            seventhLapse.NextRepetitions,
            seventhLapse.NextLapseCount,
            seventhLapse.NextDueDate,
            seventhLapse.NextState,
            seventhLapse.IsLeech);
        var eighthLapse = Sm2Scheduler.Evaluate(afterSeventh, ReviewQuality.ButtonForgot, Day0);
        Assert.Equal(ReviewQuality.LeechLapseThreshold, eighthLapse.NextLapseCount);
        Assert.True(eighthLapse.IsLeech);

        // Nhớ lại bằng nút Dễ (5) sau khi đã bị gắn Leech vẫn giữ nguyên cờ IsLeech = true
        var afterEighth = new Sm2StateSnapshot(
            eighthLapse.NextEaseFactor,
            eighthLapse.NextIntervalDays,
            eighthLapse.NextRepetitions,
            eighthLapse.NextLapseCount,
            eighthLapse.NextDueDate,
            eighthLapse.NextState,
            eighthLapse.IsLeech);
        var recoveredRecall = Sm2Scheduler.Evaluate(afterEighth, ReviewQuality.ButtonEasy, Day0);
        Assert.True(recoveredRecall.IsRecall);
        Assert.Equal(8, recoveredRecall.NextLapseCount);
        Assert.True(recoveredRecall.IsLeech);
    }

    /// <summary>
    /// CA-13 (Biên trần MaxIntervalDays = 36_500 và chống tràn DateOnly.MaxValue):
    /// Chuỗi bấm Dễ dài hạn bị kẹp an toàn tại trần 36.500 ngày và không bao giờ ném ngoại lệ tràn ngày
    /// kể cả khi ngày học nằm sát DateOnly.MaxValue.
    /// </summary>
    [Fact]
    [Trait("Requirement", "FR-003")]
    [Trait("Case", "CA-13")]
    public void CA13_Upper_ceiling_clamps_IntervalDays_at_MaxIntervalDays_and_saturates_at_DateOnly_MaxValue()
    {
        var progress = new UserKanjiProgress(Guid.NewGuid(), kanjiId: 113);
        var studyDate = Day0;

        for (var i = 0; i < 40; i++)
        {
            progress.RecordReview(Guid.NewGuid(), ReviewQuality.ButtonEasy, 500, studyDate, UtcT0.AddDays(i));
            Assert.InRange(progress.IntervalDays, 1, ReviewQuality.MaxIntervalDays);
            Assert.NotNull(progress.DueDate);
            studyDate = progress.DueDate.Value;
        }

        Assert.Equal(ReviewQuality.MaxIntervalDays, progress.IntervalDays);

        var nearMaxDay = DateOnly.MaxValue.AddDays(-5);
        var clamped = Sm2Scheduler.Evaluate(progress.ToSnapshot(), ReviewQuality.ButtonGood, nearMaxDay);
        Assert.Equal(ReviewQuality.MaxIntervalDays, clamped.NextIntervalDays);
        Assert.Equal(DateOnly.MaxValue, clamped.NextDueDate);
    }

    /// <summary>
    /// CA-14 (Biên chuyển giao nửa đêm 23:59:59 -> 00:00:00 theo múi giờ người học và fallback UTC):
    /// Kiểm tra chính xác khoảnh khắc 16:59:59 UTC (23:59:59 UTC+7) so với đúng 17:00:00 UTC (00:00:00 UTC+7 ngày hôm sau)
    /// tại múi giờ Asia/Ho_Chi_Minh, xử lý DateTimeKind.Local và tự động fallback về UTC khi múi giờ rỗng/sai.
    /// </summary>
    [Fact]
    [Trait("Requirement", "FR-003")]
    [Trait("Requirement", "FR-004")]
    [Trait("Case", "CA-14")]
    public void CA14_StudyDateResolver_handles_exact_midnight_boundary_in_Asia_Ho_Chi_Minh_Local_DateTimeKind_and_UTC_fallback()
    {
        // 16:59:59 UTC ngày 07/12/2026 = 23:59:59 giờ Việt Nam (UTC+7) -> ngày học 07/12/2026
        var oneSecondBeforeMidnightVnUtc = new DateTime(2026, 12, 7, 16, 59, 59, DateTimeKind.Utc);
        // Đúng 17:00:00 UTC ngày 07/12/2026 = 00:00:00 giờ Việt Nam (UTC+7) -> bước sang ngày học 08/12/2026
        var exactMidnightVnUtc = new DateTime(2026, 12, 7, 17, 0, 0, DateTimeKind.Utc);

        Assert.Equal(new DateOnly(2026, 12, 7), StudyDateResolver.ResolveStudyDate(oneSecondBeforeMidnightVnUtc, "Asia/Ho_Chi_Minh"));
        Assert.Equal(new DateOnly(2026, 12, 8), StudyDateResolver.ResolveStudyDate(exactMidnightVnUtc, "Asia/Ho_Chi_Minh"));

        // DateTimeKind.Local được chuẩn hóa chính xác về UTC trước khi đổi sang múi giờ đích
        var localKindInstant = exactMidnightVnUtc.ToLocalTime();
        Assert.Equal(DateTimeKind.Local, localKindInstant.Kind);
        Assert.Equal(new DateOnly(2026, 12, 8), StudyDateResolver.ResolveStudyDate(localKindInstant, "Asia/Ho_Chi_Minh"));

        // Múi giờ null, khoảng trắng, "UTC", "Etc/UTC" hoặc ID không tồn tại đều fallback an toàn về UTC
        Assert.Equal(new DateOnly(2026, 12, 7), StudyDateResolver.ResolveStudyDate(exactMidnightVnUtc, null));
        Assert.Equal(new DateOnly(2026, 12, 7), StudyDateResolver.ResolveStudyDate(exactMidnightVnUtc, "   "));
        Assert.Equal(new DateOnly(2026, 12, 7), StudyDateResolver.ResolveStudyDate(exactMidnightVnUtc, "UTC"));
        Assert.Equal(new DateOnly(2026, 12, 7), StudyDateResolver.ResolveStudyDate(exactMidnightVnUtc, "Etc/UTC"));
        Assert.Equal(new DateOnly(2026, 12, 7), StudyDateResolver.ResolveStudyDate(exactMidnightVnUtc, "Invalid/Timezone_Id"));

        var cardBefore = new UserKanjiProgress(Guid.NewGuid(), kanjiId: 1);
        cardBefore.RecordReview(Guid.NewGuid(), ReviewQuality.ButtonGood, 900, oneSecondBeforeMidnightVnUtc, "Asia/Ho_Chi_Minh");
        Assert.Equal(new DateOnly(2026, 12, 8), cardBefore.DueDate);

        var cardAtMidnight = new UserKanjiProgress(Guid.NewGuid(), kanjiId: 2);
        cardAtMidnight.RecordReview(Guid.NewGuid(), ReviewQuality.ButtonGood, 900, exactMidnightVnUtc, "Asia/Ho_Chi_Minh");
        Assert.Equal(new DateOnly(2026, 12, 9), cardAtMidnight.DueDate);
    }

    /// <summary>
    /// CA-15 (Biên kiểm tra hạn ôn tập IsDueOnOrBefore &amp; tính idempotent của StartLearning):
    /// Thẻ New chưa có DueDate trả về false; sau khi StartLearning(Day0), kiểm tra tại biên Day0 - 1 (false),
    /// đúng Day0 (true), Day0 + 1 (true), và gọi lại StartLearning không ghi đè lịch hiện có.
    /// </summary>
    [Fact]
    [Trait("Requirement", "FR-003")]
    [Trait("Requirement", "FR-004")]
    [Trait("Case", "CA-15")]
    public void CA15_IsDueOnOrBefore_and_StartLearning_enforce_exact_due_date_boundaries_and_idempotency()
    {
        var progress = new UserKanjiProgress(Guid.NewGuid(), kanjiId: 115);

        Assert.False(progress.IsDueOnOrBefore(Day0));
        Assert.Equal(0, progress.GetOverdueDays(Day0));

        progress.StartLearning(Day0);
        Assert.Equal(KanjiProgressState.Learning, progress.State);
        Assert.Equal(Day0, progress.DueDate);

        Assert.False(progress.IsDueOnOrBefore(Day0.AddDays(-1)));
        Assert.True(progress.IsDueOnOrBefore(Day0));
        Assert.True(progress.IsDueOnOrBefore(Day0.AddDays(1)));
        Assert.Equal(1, progress.GetOverdueDays(Day0.AddDays(1)));

        // Gọi StartLearning lần hai vào ngày khác không ghi đè DueDate hay State hiện có
        progress.StartLearning(Day0.AddDays(5));
        Assert.Equal(Day0, progress.DueDate);
    }

    /// <summary>
    /// CA-16 (Biên ngoại lệ đầu vào không hợp lệ trên Sm2Scheduler, ReviewQuality và UserKanjiProgress):
    /// Chặn cứng rating ngoài đoạn [0..5] (biên -1 và 6), EaseFactor &lt; 1.30 (1.2999, NaN, Infinity),
    /// tham số âm, ClientEventId rỗng và timeTakenMs âm.
    /// </summary>
    [Fact]
    [Trait("Requirement", "FR-003")]
    [Trait("Case", "CA-16")]
    public void CA16_Guard_clauses_reject_out_of_range_ratings_invalid_EaseFactor_and_negative_parameters()
    {
        // Biên ngoài thang điểm [0..5]: -1 và 6
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            Sm2Scheduler.Evaluate(Sm2StateSnapshot.Initial, rating: -1, Day0));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            Sm2Scheduler.Evaluate(Sm2StateSnapshot.Initial, rating: 6, Day0));

        // Biên dưới sàn EaseFactor = 1.30 và giá trị dấu phẩy động đặc biệt
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            Sm2Scheduler.Evaluate(Sm2StateSnapshot.Initial with { EaseFactor = 1.2999 }, ReviewQuality.ButtonGood, Day0));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            Sm2Scheduler.Evaluate(Sm2StateSnapshot.Initial with { EaseFactor = double.NaN }, ReviewQuality.ButtonGood, Day0));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            Sm2Scheduler.Evaluate(Sm2StateSnapshot.Initial with { EaseFactor = double.PositiveInfinity }, ReviewQuality.ButtonGood, Day0));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            Sm2Scheduler.Evaluate(Sm2StateSnapshot.Initial with { EaseFactor = double.NegativeInfinity }, ReviewQuality.ButtonGood, Day0));

        // Các trường đếm âm trên Snapshot & tham số hàm tính khoảng cách ngày
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            Sm2Scheduler.Evaluate(Sm2StateSnapshot.Initial with { IntervalDays = -1 }, ReviewQuality.ButtonGood, Day0));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            Sm2Scheduler.Evaluate(Sm2StateSnapshot.Initial with { Repetitions = -1 }, ReviewQuality.ButtonGood, Day0));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            Sm2Scheduler.Evaluate(Sm2StateSnapshot.Initial with { LapseCount = -1 }, ReviewQuality.ButtonGood, Day0));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            Sm2Scheduler.CalculateRecallIntervalDays(nextRepetitions: 0, previousIntervalDays: 0, overdueDays: 0, previousEaseFactor: 2.5));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            Sm2Scheduler.CalculateRecallIntervalDays(nextRepetitions: 3, previousIntervalDays: -1, overdueDays: 0, previousEaseFactor: 2.5));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            Sm2Scheduler.CalculateRecallIntervalDays(nextRepetitions: 3, previousIntervalDays: 6, overdueDays: -1, previousEaseFactor: 2.5));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            Sm2Scheduler.CalculateRecallIntervalDays(nextRepetitions: 3, previousIntervalDays: 6, overdueDays: 0, previousEaseFactor: 1.29));

        // Bất biến trên Aggregate UserKanjiProgress khi ghi nhận lượt ôn
        var progress = new UserKanjiProgress(Guid.NewGuid(), kanjiId: 116);
        Assert.Throws<ArgumentException>(() =>
            progress.RecordReview(Guid.Empty, ReviewQuality.ButtonGood, timeTakenMs: 500, Day0, UtcT0));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            progress.RecordReview(Guid.NewGuid(), ReviewQuality.ButtonGood, timeTakenMs: -1, Day0, UtcT0));
    }
}
