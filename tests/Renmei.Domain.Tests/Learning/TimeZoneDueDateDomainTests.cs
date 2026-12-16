using Renmei.Domain.Exceptions;
using Renmei.Domain.Learning;
using Renmei.Domain.Users;

namespace Renmei.Domain.Tests.Learning;

public sealed class TimeZoneDueDateDomainTests
{
    [Theory]
    [Trait("Requirement", "FR-003")]
    [Trait("Requirement", "FR-004")]
    [InlineData("Asia/Ho_Chi_Minh", 2026, 12, 16, 2026, 12, 17)] // 17:30Z ngày 15/12 = 00:30 ngày 16/12 tại Việt Nam (+07) -> DueDate = 17/12
    [InlineData("Asia/Saigon", 2026, 12, 16, 2026, 12, 17)]      // Alias IANA cũ của Việt Nam -> chuẩn hóa sang Asia/Ho_Chi_Minh
    [InlineData("Asia/Tokyo", 2026, 12, 16, 2026, 12, 17)]       // 17:30Z ngày 15/12 = 02:30 ngày 16/12 tại Nhật Bản (+09) -> DueDate = 17/12
    [InlineData("UTC", 2026, 12, 15, 2026, 12, 16)]              // 17:30Z ngày 15/12 tại UTC -> DueDate = 16/12
    [InlineData("America/Los_Angeles", 2026, 12, 15, 2026, 12, 16)] // 17:30Z ngày 15/12 = 09:30 ngày 15/12 tại Mỹ (-08) -> DueDate = 16/12
    public void RecordReview_stores_ReviewedAt_in_UTC_while_computing_DueDate_in_user_TimeZone(
        string userTimeZone,
        int expectedLocalYear,
        int expectedLocalMonth,
        int expectedLocalDay,
        int expectedDueYear,
        int expectedDueMonth,
        int expectedDueDay)
    {
        var reviewedAtUtc = new DateTime(2026, 12, 15, 17, 30, 0, DateTimeKind.Utc);
        var expectedLocalDate = new DateOnly(expectedLocalYear, expectedLocalMonth, expectedLocalDay);
        var expectedDueDate = new DateOnly(expectedDueYear, expectedDueMonth, expectedDueDay);

        Assert.Equal(expectedLocalDate, StudyDateResolver.ResolveStudyDate(reviewedAtUtc, userTimeZone));
        Assert.Equal(expectedDueDate, StudyDateResolver.CalculateDueDateFromUtc(reviewedAtUtc, intervalDays: 1, isRecall: true, userTimeZone));
        Assert.Equal(expectedLocalDate, StudyDateResolver.CalculateDueDateFromUtc(reviewedAtUtc, intervalDays: 1, isRecall: false, userTimeZone));

        var progress = new UserKanjiProgress(Guid.NewGuid(), kanjiId: 10);
        var log = progress.RecordReview(
            Guid.NewGuid(),
            ReviewQuality.ButtonGood,
            timeTakenMs: 900,
            reviewedAtUtc: reviewedAtUtc,
            userTimeZoneId: userTimeZone);

        // Mốc thời gian luôn lưu chuẩn UTC
        Assert.Equal(DateTimeKind.Utc, log.ReviewedAt.Kind);
        Assert.Equal(reviewedAtUtc, log.ReviewedAt);
        Assert.Equal(DateTimeKind.Utc, progress.LastReviewedAt!.Value.Kind);
        Assert.Equal(reviewedAtUtc, progress.LastReviewedAt);

        // Nhưng DueDate được tính theo ngày lịch tại TimeZone của người học
        Assert.Equal(expectedDueDate, progress.DueDate);
    }

    [Fact]
    [Trait("Requirement", "FR-003")]
    public void Overdue_days_and_next_DueDate_depend_on_user_local_midnight_for_identical_UTC_instant()
    {
        // Cùng một thời điểm UTC 2026-12-16T05:30:00Z:
        // - Học viên tại Los Angeles (-08:00): đang là 21:30 tối ngày 15/12 -> đúng hạn (Overdue = 0), Interval = round(10 * 2.5) = 25
        // - Học viên tại Việt Nam (+07:00): đã là 12:30 trưa ngày 16/12 -> trễ N = 1 ngày (FR-003 AC-05), Interval = round((10 + 1) * 2.5) = 28
        var instantUtc = new DateTime(2026, 12, 16, 5, 30, 0, DateTimeKind.Utc);
        var priorDueDate = new DateOnly(2026, 12, 15);
        var snapshot = new Sm2StateSnapshot(
            EaseFactor: 2.5,
            IntervalDays: 10,
            Repetitions: 3,
            LapseCount: 0,
            DueDate: priorDueDate,
            State: KanjiProgressState.Review,
            IsLeech: false);

        var laStudyDate = StudyDateResolver.ResolveStudyDate(instantUtc, "America/Los_Angeles");
        var vnStudyDate = StudyDateResolver.ResolveStudyDate(instantUtc, "Asia/Ho_Chi_Minh");

        Assert.Equal(new DateOnly(2026, 12, 15), laStudyDate);
        Assert.Equal(new DateOnly(2026, 12, 16), vnStudyDate);

        var laOutcome = Sm2Scheduler.Evaluate(snapshot, ReviewQuality.ButtonGood, laStudyDate);
        var vnOutcome = Sm2Scheduler.Evaluate(snapshot, ReviewQuality.ButtonGood, vnStudyDate);

        Assert.Equal(0, laOutcome.OverdueDays);
        Assert.Equal(25, laOutcome.NextIntervalDays);
        Assert.Equal(new DateOnly(2027, 1, 9), laOutcome.NextDueDate);

        Assert.Equal(1, vnOutcome.OverdueDays);
        Assert.Equal(28, vnOutcome.NextIntervalDays);
        Assert.Equal(new DateOnly(2027, 1, 13), vnOutcome.NextDueDate);
    }

    [Fact]
    [Trait("Requirement", "FR-004")]
    public void StudyDateResolver_handles_DST_spring_forward_23h_day_and_fall_back_25h_day_in_UTC()
    {
        // Tại America/New_York năm 2026:
        // - 08/03/2026 (Spring Forward 02:00 -> 03:00): ngày chỉ dài đúng 23 giờ tính theo UTC (05:00Z -> 04:00Z hôm sau)
        // - 01/11/2026 (Fall Back 02:00 -> 01:00): ngày dài đúng 25 giờ tính theo UTC (04:00Z -> 05:00Z hôm sau)
        var (springStart, springEnd) = StudyDateResolver.GetUtcDayRange(new DateOnly(2026, 3, 8), "America/New_York");
        Assert.Equal(DateTimeKind.Utc, springStart.Kind);
        Assert.Equal(DateTimeKind.Utc, springEnd.Kind);
        Assert.Equal(TimeSpan.FromHours(23), springEnd - springStart);

        var (fallStart, fallEnd) = StudyDateResolver.GetUtcDayRange(new DateOnly(2026, 11, 1), "America/New_York");
        Assert.Equal(DateTimeKind.Utc, fallStart.Kind);
        Assert.Equal(DateTimeKind.Utc, fallEnd.Kind);
        Assert.Equal(TimeSpan.FromHours(25), fallEnd - fallStart);
    }

    [Fact]
    [Trait("Requirement", "FR-004")]
    public void User_SetTimeZone_and_RealignUntouchedNewCardDueDate_validate_identifiers_and_preserve_reviewed_cards()
    {
        var user = new User("tz@renmei.vn", "hash", "Học Viên", new DateTime(2026, 12, 16, 10, 0, 0, DateTimeKind.Unspecified), true);
        Assert.Equal("UTC", user.TimeZone);
        Assert.Equal(DateTimeKind.Utc, user.CreatedAt.Kind);

        user.SetTimeZone("Asia/Saigon");
        Assert.Equal("Asia/Ho_Chi_Minh", user.TimeZone);

        user.SetTimeZone("Etc/UTC");
        Assert.Equal("UTC", user.TimeZone);

        var ex = Assert.Throws<DomainException>(() => user.SetTimeZone("Mars/Olympus_Mons"));
        Assert.Equal("user-invalid-timezone", ex.Code);

        // Thẻ mới chưa ôn tập được căn chỉnh sang ngày cục bộ mới, còn thẻ đã từng ôn tập giữ nguyên tuyệt đối DueDate SM-2
        var untouched = new UserKanjiProgress(user.Id, kanjiId: 1);
        untouched.StartLearning(new DateOnly(2026, 12, 15));
        untouched.RealignUntouchedNewCardDueDate(new DateOnly(2026, 12, 16));
        Assert.Equal(new DateOnly(2026, 12, 16), untouched.DueDate);

        var reviewed = new UserKanjiProgress(user.Id, kanjiId: 2);
        reviewed.RecordReview(
            Guid.NewGuid(),
            ReviewQuality.ButtonGood,
            800,
            new DateOnly(2026, 12, 15),
            new DateTime(2026, 12, 15, 10, 0, 0, DateTimeKind.Utc));
        var scheduledDueDate = reviewed.DueDate;
        reviewed.RealignUntouchedNewCardDueDate(new DateOnly(2026, 12, 20));
        Assert.Equal(scheduledDueDate, reviewed.DueDate);
    }
}
