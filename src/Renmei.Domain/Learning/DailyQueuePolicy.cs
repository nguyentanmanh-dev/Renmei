namespace Renmei.Domain.Learning;

public enum DailyQueuePriorityGroup
{
    Overdue = 0,
    DueTodayReview = 1,
    New = 2
}

public readonly record struct DailyQueueOrderingCandidate(
    int KanjiId,
    int KanjiJlptLevel,
    KanjiProgressState State,
    DateOnly DueDate,
    DateTime? LastReviewedAt,
    int IntervalDays,
    int Repetitions,
    int LapseCount);

/// <summary>
/// Quy tắc miền cho hàng đợi học hằng ngày (FR-004 AC-01..AC-03):
/// 1. Phân loại và sắp xếp nghiêm ngặt theo thứ tự ưu tiên AC-03:
///    Chữ bị "Quên" hoặc quá hạn từ ngày cũ (Overdue) -> Bài ôn đúng hạn hôm nay (DueTodayReview) -> Chữ mới theo mục tiêu ngày (New).
/// 2. Điều chỉnh hạn mức nạp tự động chữ mới khi tồn đọng bài ôn tập.
/// </summary>
public static class DailyQueuePolicy
{
    public const int MinOverdueSoftThreshold = 5;
    public const int MinOverdueHardThreshold = 15;
    public const int OverdueHardMultiplier = 3;

    public const int MinTotalReviewSoftCap = 15;
    public const int MinTotalReviewHardCap = 30;
    public const int TotalReviewSoftMultiplier = 3;
    public const int TotalReviewHardMultiplier = 5;

    public static DailyQueuePriorityGroup ClassifyCard(UserKanjiProgress progress, DateOnly todayStudyDate)
    {
        ArgumentNullException.ThrowIfNull(progress);

        if (progress.State == KanjiProgressState.New || progress.DueDate is null)
        {
            throw new ArgumentException("Only active scheduled progress cards can be classified into the daily queue.", nameof(progress));
        }

        return ClassifyCard(
            progress.State,
            progress.DueDate.Value,
            progress.LastReviewedAt,
            progress.Repetitions,
            progress.LapseCount,
            todayStudyDate);
    }

    public static DailyQueuePriorityGroup ClassifyCard(
        KanjiProgressState state,
        DateOnly dueDate,
        DateTime? lastReviewedAt,
        int repetitions,
        int lapseCount,
        DateOnly todayStudyDate)
    {
        if (state == KanjiProgressState.New)
        {
            throw new ArgumentException("Unstarted New cards cannot be classified as due queue items.", nameof(state));
        }

        if (state == KanjiProgressState.Learning
            && lastReviewedAt is null
            && repetitions == 0
            && lapseCount == 0)
        {
            return DailyQueuePriorityGroup.New;
        }

        if (dueDate < todayStudyDate
            || (state == KanjiProgressState.Learning && lapseCount > 0 && repetitions == 0))
        {
            return DailyQueuePriorityGroup.Overdue;
        }

        return DailyQueuePriorityGroup.DueTodayReview;
    }

    /// <summary>
    /// Sinh khóa sắp xếp tất định chuẩn FR-004 AC-03:
    /// - Nhóm 0 (Overdue): Quá hạn lâu nhất lên trước (DueDate tăng dần -> chữ quên trong ngày), cùng ngày ưu tiên LapseCount cao hơn rồi KanjiId tăng dần.
    /// - Nhóm 1 (DueTodayReview): Ưu tiên thẻ có IntervalDays ngắn hơn (trí nhớ còn mong manh), sau đó LapseCount cao hơn rồi KanjiId tăng dần.
    /// - Nhóm 2 (New): Ưu tiên cấp JLPT mục tiêu hiện tại của người học, sau đó cấp dễ hơn đã mở khóa rồi KanjiId tăng dần.
    /// </summary>
    public static (int GroupRank, int PrimarySort, int SecondarySort, int TertiarySort) GetPrioritySortKey(
        DailyQueueOrderingCandidate candidate,
        DateOnly todayStudyDate,
        int effectiveUserJlptLevel)
    {
        var group = ClassifyCard(
            candidate.State,
            candidate.DueDate,
            candidate.LastReviewedAt,
            candidate.Repetitions,
            candidate.LapseCount,
            todayStudyDate);

        return group switch
        {
            DailyQueuePriorityGroup.Overdue => (
                GroupRank: (int)DailyQueuePriorityGroup.Overdue,
                PrimarySort: candidate.DueDate.DayNumber,
                SecondarySort: -candidate.LapseCount,
                TertiarySort: candidate.KanjiId),

            DailyQueuePriorityGroup.DueTodayReview => (
                GroupRank: (int)DailyQueuePriorityGroup.DueTodayReview,
                PrimarySort: candidate.IntervalDays,
                SecondarySort: -candidate.LapseCount,
                TertiarySort: candidate.KanjiId),

            _ => (
                GroupRank: (int)DailyQueuePriorityGroup.New,
                PrimarySort: candidate.KanjiJlptLevel == effectiveUserJlptLevel ? 0 : 1,
                SecondarySort: -candidate.KanjiJlptLevel,
                TertiarySort: candidate.KanjiId)
        };
    }

    public static IReadOnlyList<T> OrderByDailyPriority<T>(
        IEnumerable<T> items,
        Func<T, DailyQueueOrderingCandidate> selector,
        DateOnly todayStudyDate,
        int effectiveUserJlptLevel)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(selector);

        return items
            .Select(item => (Item: item, Key: GetPrioritySortKey(selector(item), todayStudyDate, effectiveUserJlptLevel)))
            .OrderBy(x => x.Key.GroupRank)
            .ThenBy(x => x.Key.PrimarySort)
            .ThenBy(x => x.Key.SecondarySort)
            .ThenBy(x => x.Key.TertiarySort)
            .Select(x => x.Item)
            .ToList();
    }

    public static int GetOverdueSoftThreshold(int dailyNewCardGoal)
    {
        ValidateGoal(dailyNewCardGoal);
        return Math.Max(MinOverdueSoftThreshold, dailyNewCardGoal);
    }

    public static int GetOverdueHardThreshold(int dailyNewCardGoal)
    {
        ValidateGoal(dailyNewCardGoal);
        return Math.Max(MinOverdueHardThreshold, dailyNewCardGoal * OverdueHardMultiplier);
    }

    public static int GetTotalReviewSoftCap(int dailyNewCardGoal)
    {
        ValidateGoal(dailyNewCardGoal);
        return Math.Max(MinTotalReviewSoftCap, dailyNewCardGoal * TotalReviewSoftMultiplier);
    }

    public static int GetTotalReviewHardCap(int dailyNewCardGoal)
    {
        ValidateGoal(dailyNewCardGoal);
        return Math.Max(MinTotalReviewHardCap, dailyNewCardGoal * TotalReviewHardMultiplier);
    }

    public static int CalculateAdjustedNewCardGoal(
        int dailyNewCardGoal,
        int overdueCardsCount,
        int dueTodayReviewCardsCount = 0)
    {
        ValidateGoal(dailyNewCardGoal);

        if (overdueCardsCount < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(overdueCardsCount), "Overdue cards count cannot be negative.");
        }

        if (dueTodayReviewCardsCount < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(dueTodayReviewCardsCount), "Due-today review cards count cannot be negative.");
        }

        var adjustedByOverdue = ScaleGoalByLoad(
            dailyNewCardGoal,
            load: overdueCardsCount,
            softThreshold: GetOverdueSoftThreshold(dailyNewCardGoal),
            hardThreshold: GetOverdueHardThreshold(dailyNewCardGoal));

        var totalDueReviews = overdueCardsCount + dueTodayReviewCardsCount;
        var adjustedByTotalReviews = ScaleGoalByLoad(
            dailyNewCardGoal,
            load: totalDueReviews,
            softThreshold: GetTotalReviewSoftCap(dailyNewCardGoal),
            hardThreshold: GetTotalReviewHardCap(dailyNewCardGoal));

        return Math.Min(adjustedByOverdue, adjustedByTotalReviews);
    }

    private static int ScaleGoalByLoad(int goal, int load, int softThreshold, int hardThreshold)
    {
        if (load <= softThreshold)
        {
            return goal;
        }

        if (load >= hardThreshold)
        {
            return 0;
        }

        var remainingRatio = (double)(hardThreshold - load) / (hardThreshold - softThreshold);
        return (int)Math.Round(goal * remainingRatio, MidpointRounding.AwayFromZero);
    }

    private static void ValidateGoal(int dailyNewCardGoal)
    {
        if (dailyNewCardGoal <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(dailyNewCardGoal), "DailyNewCardGoal must be greater than 0.");
        }
    }
}
