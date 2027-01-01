using Renmei.Domain.Exceptions;
using Renmei.Domain.Placement;
using Renmei.Domain.Users;

namespace Renmei.Domain.Tests;

public sealed class PlacementDomainTests
{
    private static readonly DateTime StartedAtUtc = new(2026, 12, 14, 9, 0, 0, DateTimeKind.Utc);

    private static PlacementQuestion BuildValidQuestion(int id, int jlptLevel, bool isActive = true)
    {
        var q = new PlacementQuestion(
            $"Câu hỏi trình độ N{jlptLevel} #{id}",
            jlptLevel,
            [
                ($"Đáp án đúng #{id}", true),
                ($"Phương án nhiễu B #{id}", false),
                ($"Phương án nhiễu C #{id}", false),
                ($"Phương án nhiễu D #{id}", false)
            ],
            kanjiId: null,
            isActive: isActive);

        typeof(PlacementQuestion).GetProperty(nameof(PlacementQuestion.Id))!.SetValue(q, id);
        var optIndex = 1;
        foreach (var opt in q.Options)
        {
            typeof(PlacementOption).GetProperty(nameof(PlacementOption.Id))!.SetValue(opt, (id * 10) + optIndex);
            typeof(PlacementOption).GetProperty(nameof(PlacementOption.QuestionId))!.SetValue(opt, id);
            optIndex++;
        }

        return q;
    }

    private static List<PlacementQuestion> BuildFixed25Bank()
    {
        var list = new List<PlacementQuestion>(25);
        var id = 1;
        for (var level = 5; level >= 1; level--)
        {
            for (var i = 0; i < 5; i++)
            {
                list.Add(BuildValidQuestion(id++, level));
            }
        }

        return list;
    }

    [Fact]
    [Trait("Requirement", "FR-002")]
    [Trait("Requirement", "FR-014")]
    public void PlacementQuestion_enforces_content_level_and_single_correct_option_invariants()
    {
        Assert.Throws<DomainException>(() => new PlacementQuestion("   ", 5));
        Assert.Throws<DomainException>(() => new PlacementQuestion("Hợp lệ", 0));
        Assert.Throws<DomainException>(() => new PlacementQuestion("Hợp lệ", 6));
        Assert.Throws<DomainException>(() => new PlacementQuestion("Hợp lệ", 5, kanjiId: 0));

        // Ít hơn 2 lựa chọn -> chặn
        var tooFew = Assert.Throws<DomainException>(() =>
            new PlacementQuestion("Câu hỏi", 5, [("Một đáp án", true)]));
        Assert.Equal("placement-question-invalid-options", tooFew.Code);

        // Không có đáp án đúng -> chặn
        var noneCorrect = Assert.Throws<DomainException>(() =>
            new PlacementQuestion("Câu hỏi", 5, [("A", false), ("B", false)]));
        Assert.Equal("placement-question-invalid-options", noneCorrect.Code);

        // Có 2 đáp án đúng -> chặn (FR-014 AC-01)
        var multiCorrect = Assert.Throws<DomainException>(() =>
            new PlacementQuestion("Câu hỏi", 5, [("A", true), ("B", true), ("C", false)]));
        Assert.Equal("placement-question-invalid-options", multiCorrect.Code);

        var valid = new PlacementQuestion("  Cách đọc 先生?  ", 5, [("せんせい", true), ("がくせい", false)], kanjiId: 12);
        Assert.Equal("Cách đọc 先生?", valid.Content);
        Assert.Equal(5, valid.JlptLevel);
        Assert.Equal(12, valid.KanjiId);
        Assert.True(valid.IsActive);
        Assert.Equal(2, valid.Options.Count);

        valid.SetActive(false);
        Assert.False(valid.IsActive);
    }

    [Fact]
    [Trait("Requirement", "FR-002")]
    public void PlacementAttempt_enforces_20_to_30_fixed_question_window_and_status_transitions()
    {
        var userId = Guid.NewGuid();
        Assert.Throws<ArgumentException>(() => new PlacementAttempt(Guid.Empty, 25, StartedAtUtc));
        Assert.Throws<DomainException>(() => new PlacementAttempt(userId, 19, StartedAtUtc));
        Assert.Throws<DomainException>(() => new PlacementAttempt(userId, 31, StartedAtUtc));

        var attempt = new PlacementAttempt(userId, 20, StartedAtUtc);
        Assert.Equal(PlacementAttemptStatus.InProgress, attempt.Status);
        Assert.Null(attempt.SuggestedLevel);
        Assert.Null(attempt.CompletedAt);

        var answers = Enumerable.Range(1, 20)
            .Select(qId => new PlacementAttemptAnswer(attempt.Id, qId, qId * 10, isCorrect: qId <= 10, StartedAtUtc.AddMinutes(5)))
            .ToList();

        attempt.Complete(answers, correctCount: 10, scorePercentage: 50.0, suggestedLevel: 4, StartedAtUtc.AddMinutes(5));
        Assert.Equal(PlacementAttemptStatus.Completed, attempt.Status);
        Assert.Equal(10, attempt.CorrectCount);
        Assert.Equal(50.0, attempt.ScorePercentage);
        Assert.Equal(4, attempt.SuggestedLevel);
        Assert.Equal(20, attempt.Answers.Count);

        // Đã hoàn thành thì không thể nộp lại hoặc hủy bỏ
        Assert.Throws<DomainException>(() =>
            attempt.Complete(answers, 10, 50.0, 4, StartedAtUtc.AddMinutes(6)));
        Assert.Throws<DomainException>(() =>
            attempt.Abandon(StartedAtUtc.AddMinutes(6)));

        // Câu bỏ trống không bao giờ được gắn IsCorrect = true
        Assert.Throws<DomainException>(() =>
            new PlacementAttemptAnswer(Guid.NewGuid(), 1, selectedOptionId: null, isCorrect: true, StartedAtUtc));
    }

    [Fact]
    [Trait("Requirement", "FR-002")]
    public void PlacementPolicy_SelectFixedTestSet_returns_deterministic_20_to_30_questions_ordered_N5_to_N1()
    {
        // Dưới 20 câu active -> từ chối
        var under20 = Enumerable.Range(1, 19).Select(i => BuildValidQuestion(i, 5)).ToList();
        var ex = Assert.Throws<DomainException>(() => PlacementPolicy.SelectFixedTestSet(under20));
        Assert.Equal("placement-bank-insufficient", ex.Code);

        // Đảo lộn thứ tự đầu vào của 25 câu + chèn thêm câu inactive -> vẫn trả đúng 25 câu cố định N5 -> N1
        var shuffled = BuildFixed25Bank().AsEnumerable().Reverse().ToList();
        shuffled.Add(BuildValidQuestion(99, 5, isActive: false));

        var firstPick = PlacementPolicy.SelectFixedTestSet(shuffled);
        var secondPick = PlacementPolicy.SelectFixedTestSet(shuffled);

        Assert.Equal(25, firstPick.Count);
        Assert.Equal(firstPick.Select(q => q.Id), secondPick.Select(q => q.Id));
        Assert.Equal([5, 5, 5, 5, 5, 4, 4, 4, 4, 4, 3, 3, 3, 3, 3, 2, 2, 2, 2, 2, 1, 1, 1, 1, 1], firstPick.Select(q => q.JlptLevel));

        // Khi ngân hàng vượt 30 câu (ví dụ 40 câu: 8 câu mỗi cấp) -> cố định đúng 30 câu cân bằng (6 câu mỗi cấp)
        var bank40 = new List<PlacementQuestion>();
        var nextId = 1;
        for (var level = 5; level >= 1; level--)
        {
            for (var i = 0; i < 8; i++)
            {
                bank40.Add(BuildValidQuestion(nextId++, level));
            }
        }

        var capped30 = PlacementPolicy.SelectFixedTestSet(bank40);
        Assert.Equal(30, capped30.Count);
        for (var level = 5; level >= 1; level--)
        {
            Assert.Equal(6, capped30.Count(q => q.JlptLevel == level));
        }
    }

    [Theory]
    [Trait("Requirement", "FR-002")]
    [InlineData(0, 0, 0, 0, 0, 5)] // Mới bắt đầu hoàn toàn -> gợi ý N5 (5)
    [InlineData(3, 1, 0, 0, 0, 5)] // N5 chưa vững (60%) và N4 yếu -> gợi ý học từ N5 (5)
    [InlineData(1, 1, 1, 4, 0, 5)] // Đoán trúng ngẫu nhiên ở N2 nhưng hổng N5 -> vẫn gợi ý N5 (5)
    [InlineData(4, 2, 0, 0, 0, 4)] // Đã nắm vững N5 (80%), N4 đạt 40% -> gợi ý bắt đầu từ N4 (4)
    [InlineData(5, 4, 2, 0, 0, 3)] // Nắm vững N5 & N4 -> gợi ý bắt đầu từ N3 (3)
    [InlineData(3, 4, 2, 0, 0, 3)] // Sơ suất 1 câu N5 (60%) nhưng vững N4 (80%), đang học N3 (40%) -> gợi ý N3 (3)
    [InlineData(3, 4, 4, 1, 0, 2)] // Sơ suất 1 câu N5 (60%) nhưng vững cả N4 & N3 (80%) -> gợi ý N2 (2)
    [InlineData(5, 5, 4, 2, 1, 2)] // Nắm vững N5..N3 -> gợi ý bắt đầu từ N2 (2)
    [InlineData(5, 5, 5, 4, 3, 1)] // Nắm vững N5..N2 -> gợi ý bắt đầu từ N1 (1)
    public void PlacementPolicy_Evaluate_calculates_progressive_non_official_suggested_starting_level(
        int n5Correct,
        int n4Correct,
        int n3Correct,
        int n2Correct,
        int n1Correct,
        int expectedSuggestedLevel)
    {
        var bank = BuildFixed25Bank();
        var correctPerTier = new Dictionary<int, int>
        {
            [5] = n5Correct,
            [4] = n4Correct,
            [3] = n3Correct,
            [2] = n2Correct,
            [1] = n1Correct
        };

        var remainingCorrect = new Dictionary<int, int>(correctPerTier);
        var submitted = new Dictionary<int, int?>();

        foreach (var q in bank)
        {
            var pickCorrect = remainingCorrect[q.JlptLevel] > 0;
            if (pickCorrect)
            {
                remainingCorrect[q.JlptLevel]--;
            }

            var chosen = q.Options.First(o => o.IsCorrect == pickCorrect);
            submitted[q.Id] = chosen.Id;
        }

        var result = PlacementPolicy.Evaluate(Guid.NewGuid(), bank, submitted, StartedAtUtc);
        var expectedScore = n5Correct + n4Correct + n3Correct + n2Correct + n1Correct;

        Assert.Equal(expectedScore, result.CorrectCount);
        Assert.Equal(25, result.TotalQuestions);
        Assert.Equal(expectedSuggestedLevel, result.SuggestedLevel);
    }

    [Fact]
    [Trait("Requirement", "FR-002")]
    public void PlacementPolicy_Evaluate_rejects_foreign_question_or_mismatched_option()
    {
        var bank = BuildFixed25Bank();
        var attemptId = Guid.NewGuid();

        var badQuestion = new Dictionary<int, int?> { [999] = bank[0].Options.First().Id };
        var qEx = Assert.Throws<DomainException>(() =>
            PlacementPolicy.Evaluate(attemptId, bank, badQuestion, StartedAtUtc));
        Assert.Equal("placement-invalid-question", qEx.Code);

        // Gửi OptionId của câu 2 cho câu 1 -> chặn gian lận đáp án chéo
        var crossOption = new Dictionary<int, int?> { [bank[0].Id] = bank[1].Options.First(o => o.IsCorrect).Id };
        var oEx = Assert.Throws<DomainException>(() =>
            PlacementPolicy.Evaluate(attemptId, bank, crossOption, StartedAtUtc));
        Assert.Equal("placement-invalid-option", oEx.Code);
    }

    [Fact]
    [Trait("Requirement", "FR-002")]
    [Trait("Requirement", "NFR-005")]
    public void User_level_selection_and_kanji_unlocking_enforce_N5_default_and_progressive_N5_to_N1_bounds()
    {
        var user = new User("learner@renmei.vn", "hash", "Học Viên", "Asia/Ho_Chi_Minh", StartedAtUtc);

        // Chưa làm hoặc chưa chọn trình độ: CurrentLevel = null, mặc định mở khóa N5 (5) và khóa N4..N1
        Assert.Null(user.CurrentLevel);
        Assert.Equal(User.DefaultStarterJlptLevel, user.EffectiveJlptLevel);
        Assert.Equal(5, user.EffectiveJlptLevel);
        Assert.True(user.IsKanjiLevelUnlocked(5));
        Assert.False(user.IsKanjiLevelUnlocked(4));
        Assert.False(user.IsKanjiLevelUnlocked(1));

        // Luồng "Tôi đã biết trình độ" (FR-002 AC-03): chọn N3 (3) -> mở khóa N5, N4, N3 và khóa N2, N1
        user.SetCurrentLevel(3);
        Assert.Equal(3, user.CurrentLevel);
        Assert.Equal(3, user.EffectiveJlptLevel);
        Assert.True(user.IsKanjiLevelUnlocked(5));
        Assert.True(user.IsKanjiLevelUnlocked(4));
        Assert.True(user.IsKanjiLevelUnlocked(3));
        Assert.False(user.IsKanjiLevelUnlocked(2));
        Assert.False(user.IsKanjiLevelUnlocked(1));

        // Chọn N1 (1) -> mở khóa toàn bộ N5..N1
        user.SetCurrentLevel(1);
        for (var lvl = 5; lvl >= 1; lvl--)
        {
            Assert.True(user.IsKanjiLevelUnlocked(lvl));
        }

        // Luồng "Bỏ qua / Bắt đầu từ đầu" (FR-002 AC-02): đặt về mặc định N5 (5) -> chỉ mở khóa N5
        user.SetCurrentLevel(User.DefaultStarterJlptLevel);
        Assert.Equal(5, user.CurrentLevel);
        Assert.True(user.IsKanjiLevelUnlocked(5));
        Assert.False(user.IsKanjiLevelUnlocked(4));

        // Chặn cấp độ nằm ngoài biên 1..5
        var lowEx = Assert.Throws<DomainException>(() => user.SetCurrentLevel(0));
        var highEx = Assert.Throws<DomainException>(() => user.SetCurrentLevel(6));
        Assert.Equal("user-invalid-level", lowEx.Code);
        Assert.Equal("user-invalid-level", highEx.Code);
    }
}
