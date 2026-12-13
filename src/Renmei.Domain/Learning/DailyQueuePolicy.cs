namespace Renmei.Domain.Learning;

/// <summary>
/// Quy tắc miền điều chỉnh hạn mức thẻ mới tự động trong hàng đợi hằng ngày khi tồn đọng thẻ ôn tập (FR-004).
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
