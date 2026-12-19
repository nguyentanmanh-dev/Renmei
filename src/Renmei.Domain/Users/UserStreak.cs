namespace Renmei.Domain.Users;

public readonly record struct UserStreakSnapshot(
    int CurrentStreak,
    int LongestStreak,
    int StreakFreezeCount,
    DateOnly? LastStudyDate,
    DateOnly? LastFreezeGrantMonth,
    bool StreakIncreasedNow);

public class UserStreak
{
    public const int MonthlyFreezeAllowance = 3;

    private UserStreak() { }

    public UserStreak(Guid userId)
    {
        if (userId == Guid.Empty)
        {
            throw new ArgumentException("UserId cannot be empty.", nameof(userId));
        }

        UserId = userId;
    }

    public Guid UserId { get; private set; }
    public int CurrentStreak { get; private set; }
    public int LongestStreak { get; private set; }
    public DateOnly? LastStudyDate { get; private set; }
    public int StreakFreezeCount { get; private set; }
    public DateOnly? LastFreezeGrantMonth { get; private set; }

    public void SetStreakFreezeCount(int count, DateOnly? grantedForDate = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        StreakFreezeCount = count;
        if (grantedForDate.HasValue)
        {
            LastFreezeGrantMonth = GetMonthStart(grantedForDate.Value);
        }
    }

    /// <summary>
    /// Đánh giá trạng thái chuỗi ngày học và StreakFreeze tại ngày học cục bộ targetStudyDate (FR-006 AC-02, AC-03):
    /// - Cấp định mức 3 StreakFreeze mỗi đầu tháng mới.
    /// - Mỗi ngày bỏ lỡ sau LastStudyDate: nếu CurrentStreak &gt; 0 và còn StreakFreeze thì tiêu thụ 1 vật phẩm để giữ chuỗi;
    ///   nếu hết StreakFreeze thì reset CurrentStreak về 0.
    /// </summary>
    public UserStreakSnapshot EvaluateAt(DateOnly targetStudyDate)
    {
        var current = CurrentStreak;
        var longest = Math.Max(LongestStreak, current);
        var freezes = StreakFreezeCount;
        var lastStudy = LastStudyDate;
        var lastGrantMonth = LastFreezeGrantMonth;

        if (lastStudy is null)
        {
            ApplyMonthlyGrantIfNeeded(GetMonthStart(targetStudyDate), ref freezes, ref lastGrantMonth);
            return new UserStreakSnapshot(
                CurrentStreak: current,
                LongestStreak: longest,
                StreakFreezeCount: freezes,
                LastStudyDate: null,
                LastFreezeGrantMonth: lastGrantMonth,
                StreakIncreasedNow: false);
        }

        // Bảo đảm tháng của lần học gần nhất đã được khởi tạo cấp phát nếu bản ghi cũ chưa gán LastFreezeGrantMonth
        ApplyMonthlyGrantIfNeeded(GetMonthStart(lastStudy.Value), ref freezes, ref lastGrantMonth);

        if (targetStudyDate > lastStudy.Value)
        {
            var day = lastStudy.Value.AddDays(1);
            while (day < targetStudyDate)
            {
                ApplyMonthlyGrantIfNeeded(GetMonthStart(day), ref freezes, ref lastGrantMonth);

                if (current == 0)
                {
                    break;
                }

                if (freezes > 0)
                {
                    freezes--;
                }
                else
                {
                    current = 0;
                    break;
                }

                day = day.AddDays(1);
            }
        }

        ApplyMonthlyGrantIfNeeded(GetMonthStart(targetStudyDate), ref freezes, ref lastGrantMonth);

        return new UserStreakSnapshot(
            CurrentStreak: current,
            LongestStreak: Math.Max(longest, current),
            StreakFreezeCount: freezes,
            LastStudyDate: lastStudy,
            LastFreezeGrantMonth: lastGrantMonth,
            StreakIncreasedNow: false);
    }

    /// <summary>
    /// Đồng bộ trạng thái sang ngày mới vào thực thể khi không có ngày bỏ lỡ đang treo chờ học viên hoàn thành trong ngày.
    /// Giữ tính lũy đẳng tuyệt đối khi gọi GET /streak hoặc GET /stats/summary nhiều lần trong cùng một ngày.
    /// </summary>
    public bool SyncNonPendingRollover(DateOnly todayStudyDate)
    {
        var snapshot = EvaluateAt(todayStudyDate);
        var hasPendingFreezeBridge = snapshot.CurrentStreak > 0
                                     && LastStudyDate.HasValue
                                     && LastStudyDate.Value < todayStudyDate.AddDays(-1);

        if (hasPendingFreezeBridge)
        {
            return false;
        }

        if (CurrentStreak == snapshot.CurrentStreak
            && LongestStreak == snapshot.LongestStreak
            && StreakFreezeCount == snapshot.StreakFreezeCount
            && LastFreezeGrantMonth == snapshot.LastFreezeGrantMonth)
        {
            return false;
        }

        CurrentStreak = snapshot.CurrentStreak;
        LongestStreak = snapshot.LongestStreak;
        StreakFreezeCount = snapshot.StreakFreezeCount;
        LastFreezeGrantMonth = snapshot.LastFreezeGrantMonth;
        return true;
    }

    /// <summary>
    /// Ghi nhận học viên hoàn thành ít nhất 1 lượt học/ôn tập tại ngày cục bộ studyDate (FR-006 AC-01..AC-03).
    /// </summary>
    public UserStreakSnapshot RecordStudyActivity(DateOnly studyDate)
    {
        if (LastStudyDate.HasValue && studyDate == LastStudyDate.Value)
        {
            var freezes = StreakFreezeCount;
            var grantMonth = LastFreezeGrantMonth;
            ApplyMonthlyGrantIfNeeded(GetMonthStart(studyDate), ref freezes, ref grantMonth);
            StreakFreezeCount = freezes;
            LastFreezeGrantMonth = grantMonth;
            LongestStreak = Math.Max(LongestStreak, CurrentStreak);

            return new UserStreakSnapshot(
                CurrentStreak: CurrentStreak,
                LongestStreak: LongestStreak,
                StreakFreezeCount: StreakFreezeCount,
                LastStudyDate: LastStudyDate,
                LastFreezeGrantMonth: LastFreezeGrantMonth,
                StreakIncreasedNow: false);
        }

        if (LastStudyDate.HasValue && studyDate < LastStudyDate.Value)
        {
            return new UserStreakSnapshot(
                CurrentStreak: CurrentStreak,
                LongestStreak: Math.Max(LongestStreak, CurrentStreak),
                StreakFreezeCount: StreakFreezeCount,
                LastStudyDate: LastStudyDate,
                LastFreezeGrantMonth: LastFreezeGrantMonth,
                StreakIncreasedNow: false);
        }

        var rolled = EvaluateAt(studyDate);
        CurrentStreak = rolled.CurrentStreak + 1;
        LongestStreak = Math.Max(rolled.LongestStreak, CurrentStreak);
        StreakFreezeCount = rolled.StreakFreezeCount;
        LastFreezeGrantMonth = rolled.LastFreezeGrantMonth;
        LastStudyDate = studyDate;

        return new UserStreakSnapshot(
            CurrentStreak: CurrentStreak,
            LongestStreak: LongestStreak,
            StreakFreezeCount: StreakFreezeCount,
            LastStudyDate: LastStudyDate,
            LastFreezeGrantMonth: LastFreezeGrantMonth,
            StreakIncreasedNow: true);
    }

    private static DateOnly GetMonthStart(DateOnly date)
        => new(date.Year, date.Month, 1);

    private static void ApplyMonthlyGrantIfNeeded(
        DateOnly monthStart,
        ref int freezeCount,
        ref DateOnly? lastGrantMonth)
    {
        if (lastGrantMonth is null || monthStart > lastGrantMonth.Value)
        {
            freezeCount = Math.Max(freezeCount, MonthlyFreezeAllowance);
            lastGrantMonth = monthStart;
        }
    }
}
