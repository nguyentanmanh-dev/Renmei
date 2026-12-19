namespace Renmei.Domain.Learning;

public readonly record struct LevelProgressSummary(
    int Level,
    int Learned,
    int Mastered,
    int Total);

public readonly record struct KanjiProgressLevelSnapshot(
    int JlptLevel,
    KanjiProgressState State,
    DateTime? LastReviewedAt,
    int Repetitions,
    int LapseCount);

/// <summary>
/// Quy tắc tính toán thống kê học tập cho người học (FR-004):
/// tỷ lệ nhớ (Recall Rate), số chữ đã học/thuộc sâu và tiến độ chi tiết theo từng cấp JLPT N5..N1.
/// </summary>
public static class LearningStatsCalculator
{
    public const int RecallWindowDays = 7;
    public const int MinJlptLevel = 1;
    public const int MaxJlptLevel = 5;

    /// <summary>
    /// Một chữ Kanji được tính là "đã học" (Learned) khi người dùng đã thực sự hoàn thành ít nhất 1 lượt chấm điểm,
    /// hoặc đang ở trạng thái Review / Mastered. Các thẻ mới chỉ vừa nạp tự động vào hàng đợi ngày nhưng chưa học
    /// (State == Learning, LastReviewedAt == null, Repetitions == 0, LapseCount == 0) không bị đếm ảo là đã học.
    /// </summary>
    public static bool IsKanjiLearned(
        KanjiProgressState state,
        DateTime? lastReviewedAt,
        int repetitions,
        int lapseCount)
        => state is KanjiProgressState.Review or KanjiProgressState.Mastered
           || (state == KanjiProgressState.Learning
               && (lastReviewedAt is not null || repetitions > 0 || lapseCount > 0));

    public static bool IsKanjiLearned(UserKanjiProgress progress)
    {
        ArgumentNullException.ThrowIfNull(progress);
        return IsKanjiLearned(progress.State, progress.LastReviewedAt, progress.Repetitions, progress.LapseCount);
    }

    public static bool IsKanjiMastered(KanjiProgressState state)
        => state == KanjiProgressState.Mastered;

    /// <summary>
    /// Tính tỷ lệ nhớ (Recall Rate) trong đoạn [0.0 .. 1.0] dựa trên số lượt chấm đạt Nhớ (Rating &gt;= 3) trên tổng số lượt ôn.
    /// Trả về 0.0 khi chưa có lượt ôn nào để tránh chia cho 0.
    /// </summary>
    public static double CalculateRecallRate(int recalledReviewsCount, int totalReviewsCount)
    {
        if (recalledReviewsCount < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(recalledReviewsCount), "Recalled reviews count cannot be negative.");
        }

        if (totalReviewsCount < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(totalReviewsCount), "Total reviews count cannot be negative.");
        }

        if (recalledReviewsCount > totalReviewsCount)
        {
            throw new ArgumentOutOfRangeException(nameof(recalledReviewsCount), "Recalled reviews count cannot exceed total reviews count.");
        }

        if (totalReviewsCount == 0)
        {
            return 0.0;
        }

        return Math.Round((double)recalledReviewsCount / totalReviewsCount, 4, MidpointRounding.AwayFromZero);
    }

    /// <summary>
    /// Tổng hợp tiến độ học tập theo 5 cấp độ JLPT cố định theo thứ tự N5 (5) -&gt; N4 (4) -&gt; N3 (3) -&gt; N2 (2) -&gt; N1 (1).
    /// Luôn bảo đảm bất biến 0 &lt;= Mastered &lt;= Learned &lt;= Total trên mỗi cấp độ.
    /// </summary>
    public static IReadOnlyList<LevelProgressSummary> BuildLevelBreakdown(
        IReadOnlyDictionary<int, int> publishedTotalsByLevel,
        IEnumerable<KanjiProgressLevelSnapshot> userProgressOnPublishedKanji)
    {
        ArgumentNullException.ThrowIfNull(publishedTotalsByLevel);
        ArgumentNullException.ThrowIfNull(userProgressOnPublishedKanji);

        var learnedByLevel = new Dictionary<int, int>();
        var masteredByLevel = new Dictionary<int, int>();

        foreach (var item in userProgressOnPublishedKanji)
        {
            if (item.JlptLevel is < MinJlptLevel or > MaxJlptLevel)
            {
                continue;
            }

            if (IsKanjiLearned(item.State, item.LastReviewedAt, item.Repetitions, item.LapseCount))
            {
                learnedByLevel[item.JlptLevel] = learnedByLevel.GetValueOrDefault(item.JlptLevel) + 1;
            }

            if (IsKanjiMastered(item.State))
            {
                masteredByLevel[item.JlptLevel] = masteredByLevel.GetValueOrDefault(item.JlptLevel) + 1;
            }
        }

        var breakdown = new List<LevelProgressSummary>(MaxJlptLevel - MinJlptLevel + 1);
        for (var level = MaxJlptLevel; level >= MinJlptLevel; level--)
        {
            var total = Math.Max(0, publishedTotalsByLevel.GetValueOrDefault(level));
            var learned = Math.Min(total, learnedByLevel.GetValueOrDefault(level));
            var mastered = Math.Min(learned, masteredByLevel.GetValueOrDefault(level));

            breakdown.Add(new LevelProgressSummary(
                Level: level,
                Learned: learned,
                Mastered: mastered,
                Total: total));
        }

        return breakdown;
    }
}
