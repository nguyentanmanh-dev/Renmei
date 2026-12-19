using Renmei.Domain.Users;

namespace Renmei.Domain.Tests.Users;

public sealed class UserStreakDomainTests
{
    [Fact]
    [Trait("Requirement", "FR-006")]
    public void RecordStudyActivity_AC01_increments_CurrentStreak_and_LongestStreak_once_per_local_study_day_and_ignores_older_out_of_order_dates()
    {
        var streak = new UserStreak(Guid.NewGuid());
        var day1 = new DateOnly(2026, 12, 10);
        var day2 = new DateOnly(2026, 12, 11);

        var firstOnDay1 = streak.RecordStudyActivity(day1);
        Assert.Equal(1, firstOnDay1.CurrentStreak);
        Assert.Equal(1, firstOnDay1.LongestStreak);
        Assert.Equal(UserStreak.MonthlyFreezeAllowance, firstOnDay1.StreakFreezeCount);
        Assert.Equal(day1, firstOnDay1.LastStudyDate);
        Assert.True(firstOnDay1.StreakIncreasedNow);

        // Phiên ôn thứ 2 trong cùng ngày không cộng lặp streak và không bật lại cờ chúc mừng
        var secondOnDay1 = streak.RecordStudyActivity(day1);
        Assert.Equal(1, secondOnDay1.CurrentStreak);
        Assert.Equal(1, secondOnDay1.LongestStreak);
        Assert.False(secondOnDay1.StreakIncreasedNow);

        // Sang ngày kế tiếp hoàn thành ôn tập -> CurrentStreak = 2, StreakIncreasedNow = true
        var firstOnDay2 = streak.RecordStudyActivity(day2);
        Assert.Equal(2, firstOnDay2.CurrentStreak);
        Assert.Equal(2, firstOnDay2.LongestStreak);
        Assert.Equal(day2, firstOnDay2.LastStudyDate);
        Assert.True(firstOnDay2.StreakIncreasedNow);

        // Đồng bộ muộn một bản ghi offline của ngày cũ (< LastStudyDate) không làm lùi LastStudyDate hay tăng nhầm streak
        var lateOfflineFromDay1 = streak.RecordStudyActivity(day1);
        Assert.Equal(2, lateOfflineFromDay1.CurrentStreak);
        Assert.Equal(day2, lateOfflineFromDay1.LastStudyDate);
        Assert.False(lateOfflineFromDay1.StreakIncreasedNow);
    }

    [Fact]
    [Trait("Requirement", "FR-006")]
    public void EvaluateAt_AC02_resets_CurrentStreak_to_zero_on_next_day_when_day_missed_and_StreakFreezeCount_is_zero()
    {
        var streak = new UserStreak(Guid.NewGuid());
        streak.RecordStudyActivity(new DateOnly(2026, 12, 10));
        streak.RecordStudyActivity(new DateOnly(2026, 12, 11));
        streak.SetStreakFreezeCount(0, new DateOnly(2026, 12, 11));

        // Bỏ lỡ ngày 12/12 khi không còn StreakFreeze -> sang ngày 13/12 CurrentStreak reset về 0, LongestStreak vẫn giữ 2
        var afterMissedDay = streak.EvaluateAt(new DateOnly(2026, 12, 13));
        Assert.Equal(0, afterMissedDay.CurrentStreak);
        Assert.Equal(2, afterMissedDay.LongestStreak);
        Assert.Equal(0, afterMissedDay.StreakFreezeCount);
        Assert.False(afterMissedDay.StreakIncreasedNow);

        Assert.True(streak.SyncNonPendingRollover(new DateOnly(2026, 12, 13)));
        Assert.Equal(0, streak.CurrentStreak);
        Assert.Equal(2, streak.LongestStreak);

        // Học lại vào ngày 14/12 khởi động chuỗi mới = 1 nhưng vẫn bảo toàn kỷ lục LongestStreak = 2
        var restarted = streak.RecordStudyActivity(new DateOnly(2026, 12, 14));
        Assert.Equal(1, restarted.CurrentStreak);
        Assert.Equal(2, restarted.LongestStreak);
        Assert.True(restarted.StreakIncreasedNow);
    }

    [Fact]
    [Trait("Requirement", "FR-006")]
    public void EvaluateAt_and_RecordStudyActivity_AC03_grant_3_StreakFreezes_per_month_consume_1_freeze_per_missed_day_and_preserve_streak_across_month_rollover()
    {
        var streak = new UserStreak(Guid.NewGuid());
        streak.RecordStudyActivity(new DateOnly(2026, 12, 28));
        streak.RecordStudyActivity(new DateOnly(2026, 12, 29));
        Assert.Equal(2, streak.CurrentStreak);
        Assert.Equal(3, streak.StreakFreezeCount);

        // Bỏ lỡ ngày 30/12 -> sang ngày 31/12 gọi EvaluateAt nhiều lần chỉ tiêu thụ đúng 1 StreakFreeze (3 -> 2), giữ nguyên CurrentStreak = 2
        var eval1 = streak.EvaluateAt(new DateOnly(2026, 12, 31));
        var eval2 = streak.EvaluateAt(new DateOnly(2026, 12, 31));
        Assert.Equal(2, eval1.CurrentStreak);
        Assert.Equal(2, eval1.StreakFreezeCount);
        Assert.Equal(eval1, eval2);
        Assert.False(streak.SyncNonPendingRollover(new DateOnly(2026, 12, 31)));

        // Học lại vào chiều 31/12 -> chốt trừ 1 StreakFreeze của ngày 30/12 và tăng CurrentStreak lên 3
        var dec31Study = streak.RecordStudyActivity(new DateOnly(2026, 12, 31));
        Assert.Equal(3, dec31Study.CurrentStreak);
        Assert.Equal(2, dec31Study.StreakFreezeCount);
        Assert.True(dec31Study.StreakIncreasedNow);

        // Sang tháng mới 01/2027: bỏ lỡ ngày 01/01/2027 -> đầu tháng 01 được cấp lại 3 StreakFreeze, tiêu thụ 1 cho ngày 01/01 còn 2
        var jan2Eval = streak.EvaluateAt(new DateOnly(2027, 1, 2));
        Assert.Equal(3, jan2Eval.CurrentStreak);
        Assert.Equal(2, jan2Eval.StreakFreezeCount);
        Assert.Equal(new DateOnly(2027, 1, 1), jan2Eval.LastFreezeGrantMonth);
    }

    [Fact]
    [Trait("Requirement", "FR-006")]
    public void Constructor_and_SetStreakFreezeCount_enforce_domain_invariants()
    {
        Assert.Throws<ArgumentException>(() => new UserStreak(Guid.Empty));

        var streak = new UserStreak(Guid.NewGuid());
        Assert.Throws<ArgumentOutOfRangeException>(() => streak.SetStreakFreezeCount(-1));
    }
}
