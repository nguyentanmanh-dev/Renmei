using Renmei.Domain.Exceptions;

namespace Renmei.Domain.Placement;

public sealed record PlacementEvaluationResult(
    IReadOnlyList<PlacementAttemptAnswer> Answers,
    int CorrectCount,
    int TotalQuestions,
    double ScorePercentage,
    int SuggestedLevel);

public static class PlacementPolicy
{
    public const int MinFixedQuestions = 20;
    public const int MaxFixedQuestions = 30;
    public const int DefaultFixedQuestions = 25;

    public const int MinJlptLevel = 1;
    public const int MaxJlptLevel = 5;
    public const int DefaultSuggestedLevel = MaxJlptLevel;

    public const double TierMasteryThreshold = 0.80;
    public const double TierSupportThreshold = 0.60;

    public const string NonOfficialAssessmentDisclaimer =
        "Kết quả chỉ là điểm bắt đầu gợi ý, không phải đánh giá năng lực JLPT chính thức. Người dùng có thể tự chọn bất kỳ level bắt đầu từ N5 đến N1.";

    /// <summary>
    /// Tuyển chọn bộ đề cố định từ 20 đến 30 câu đang hoạt động theo thứ tự tất định:
    /// JLPT N5 (5) -> N4 (4) -> N3 (3) -> N2 (2) -> N1 (1), sau đó theo Id tăng dần.
    /// </summary>
    public static IReadOnlyList<PlacementQuestion> SelectFixedTestSet(IEnumerable<PlacementQuestion> questions)
    {
        ArgumentNullException.ThrowIfNull(questions);

        var eligible = questions
            .Where(q => q.IsActive
                        && q.Options.Count >= 2
                        && q.Options.Count(o => o.IsCorrect) == 1)
            .OrderByDescending(q => q.JlptLevel)
            .ThenBy(q => q.Id)
            .ToList();

        if (eligible.Count < MinFixedQuestions)
        {
            throw new DomainException(
                "placement-bank-insufficient",
                $"Active placement question bank has {eligible.Count} valid questions; at least {MinFixedQuestions} fixed questions are required.");
        }

        if (eligible.Count <= MaxFixedQuestions)
        {
            return eligible;
        }

        const int levelsCount = MaxJlptLevel - MinJlptLevel + 1;
        var perLevelTarget = MaxFixedQuestions / levelsCount;
        var selected = new List<PlacementQuestion>(MaxFixedQuestions);
        var selectedSet = new HashSet<PlacementQuestion>();

        for (var level = MaxJlptLevel; level >= MinJlptLevel; level--)
        {
            var tierPick = eligible
                .Where(q => q.JlptLevel == level)
                .Take(perLevelTarget);

            foreach (var item in tierPick)
            {
                if (selectedSet.Add(item))
                {
                    selected.Add(item);
                }
            }
        }

        if (selected.Count < MaxFixedQuestions)
        {
            foreach (var item in eligible)
            {
                if (selected.Count >= MaxFixedQuestions)
                {
                    break;
                }

                if (selectedSet.Add(item))
                {
                    selected.Add(item);
                }
            }
        }

        return selected
            .OrderByDescending(q => q.JlptLevel)
            .ThenBy(q => q.Id)
            .ToList();
    }

    public static PlacementEvaluationResult Evaluate(
        Guid attemptId,
        IReadOnlyList<PlacementQuestion> fixedQuestions,
        IReadOnlyDictionary<int, int?> selectedOptionByQuestionId,
        DateTime answeredAtUtc)
    {
        if (attemptId == Guid.Empty)
        {
            throw new ArgumentException("AttemptId cannot be empty.", nameof(attemptId));
        }

        ArgumentNullException.ThrowIfNull(fixedQuestions);
        ArgumentNullException.ThrowIfNull(selectedOptionByQuestionId);

        if (fixedQuestions.Count is < MinFixedQuestions or > MaxFixedQuestions)
        {
            throw new DomainException(
                "placement-invalid-question-count",
                $"Placement test evaluation requires between {MinFixedQuestions} and {MaxFixedQuestions} fixed questions.");
        }

        var fixedQuestionIds = fixedQuestions.Select(q => q.Id).ToHashSet();
        foreach (var submittedQuestionId in selectedOptionByQuestionId.Keys)
        {
            if (!fixedQuestionIds.Contains(submittedQuestionId))
            {
                throw new DomainException(
                    "placement-invalid-question",
                    $"Submitted question '{submittedQuestionId}' does not belong to the fixed placement test set.");
            }
        }

        var gradedAnswers = new List<PlacementAttemptAnswer>(fixedQuestions.Count);
        var outcomes = new List<(int JlptLevel, bool IsCorrect)>(fixedQuestions.Count);
        var correctCount = 0;

        foreach (var question in fixedQuestions)
        {
            selectedOptionByQuestionId.TryGetValue(question.Id, out var selectedOptionId);
            var isCorrect = false;

            if (selectedOptionId.HasValue)
            {
                var matchedOption = question.Options.FirstOrDefault(o => o.Id == selectedOptionId.Value);
                if (matchedOption is null)
                {
                    throw new DomainException(
                        "placement-invalid-option",
                        $"Option '{selectedOptionId.Value}' does not belong to placement question '{question.Id}'.");
                }

                isCorrect = matchedOption.IsCorrect;
            }

            if (isCorrect)
            {
                correctCount++;
            }

            outcomes.Add((question.JlptLevel, isCorrect));
            gradedAnswers.Add(new PlacementAttemptAnswer(
                attemptId,
                question.Id,
                selectedOptionId,
                isCorrect,
                answeredAtUtc));
        }

        var scorePercentage = Math.Round(
            correctCount * 100.0 / fixedQuestions.Count,
            2,
            MidpointRounding.AwayFromZero);

        var suggestedLevel = CalculateSuggestedLevel(outcomes);

        return new PlacementEvaluationResult(
            Answers: gradedAnswers,
            CorrectCount: correctCount,
            TotalQuestions: fixedQuestions.Count,
            ScorePercentage: scorePercentage,
            SuggestedLevel: suggestedLevel);
    }

    /// <summary>
    /// Tính "điểm bắt đầu gợi ý" (không phải đánh giá chính thức) theo bậc thang lũy tiến từ N5 (5) lên N1 (1):
    /// - Học viên bắt đầu mặc định ở N5 (5).
    /// - Ở mỗi bậc L (5 -> 2): nếu đạt tỷ lệ thành thạo >= 80% ở bậc L (hoặc đạt >= 60% ở bậc L và thành thạo >= 80% ngay bậc kế tiếp L-1),
    ///   hệ thống gợi ý tiến lên bậc bắt đầu L-1.
    /// - Nếu bộ câu hỏi không phân bố đủ các bậc 5..2, hệ thống quy đổi an toàn theo tỷ lệ đúng tổng thể.
    /// </summary>
    public static int CalculateSuggestedLevel(IReadOnlyList<(int JlptLevel, bool IsCorrect)> outcomes)
    {
        ArgumentNullException.ThrowIfNull(outcomes);

        if (outcomes.Count == 0)
        {
            return DefaultSuggestedLevel;
        }

        var statsByLevel = new Dictionary<int, (int Correct, int Total)>();
        var totalCorrect = 0;

        foreach (var (jlptLevel, isCorrect) in outcomes)
        {
            if (jlptLevel is < MinJlptLevel or > MaxJlptLevel)
            {
                throw new DomainException(
                    "placement-question-invalid-level",
                    $"Outcome JLPT level '{jlptLevel}' must be between {MinJlptLevel} and {MaxJlptLevel}.");
            }

            if (isCorrect)
            {
                totalCorrect++;
            }

            statsByLevel.TryGetValue(jlptLevel, out var current);
            statsByLevel[jlptLevel] = (current.Correct + (isCorrect ? 1 : 0), current.Total + 1);
        }

        var hasFoundationTiers = true;
        for (var level = MaxJlptLevel; level >= 2; level--)
        {
            if (!statsByLevel.TryGetValue(level, out var s) || s.Total == 0)
            {
                hasFoundationTiers = false;
                break;
            }
        }

        if (!hasFoundationTiers)
        {
            var overallRatio = totalCorrect / (double)outcomes.Count;
            return overallRatio switch
            {
                >= 0.85 => 1,
                >= 0.70 => 2,
                >= 0.50 => 3,
                >= 0.25 => 4,
                _ => 5
            };
        }

        var suggested = DefaultSuggestedLevel;
        for (var level = MaxJlptLevel; level >= 2; level--)
        {
            var currentStats = statsByLevel[level];
            var currentRatio = currentStats.Correct / (double)currentStats.Total;

            var hasNextStats = statsByLevel.TryGetValue(level - 1, out var nextStats) && nextStats.Total > 0;
            var nextRatio = hasNextStats ? nextStats.Correct / (double)nextStats.Total : 0.0;

            var passedCurrentTier = currentRatio >= TierMasteryThreshold
                || (currentRatio >= TierSupportThreshold && nextRatio >= TierMasteryThreshold);

            if (!passedCurrentTier)
            {
                break;
            }

            suggested = level - 1;
        }

        return suggested;
    }
}
