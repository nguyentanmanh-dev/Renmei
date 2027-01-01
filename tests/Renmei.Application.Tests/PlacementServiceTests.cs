using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Renmei.Application.Features.Kanji;
using Renmei.Application.Features.Learning;
using Renmei.Application.Features.Placement;
using Renmei.Application.Tests.Support;
using Renmei.Domain.Content;
using Renmei.Domain.Enums;
using Renmei.Domain.Learning;
using Renmei.Domain.Placement;
using Renmei.Domain.Users;
using Renmei.Infrastructure.Persistence;

namespace Renmei.Application.Tests;

public sealed class PlacementServiceTests
{
    private static readonly DateTime FixedUtc = new(2026, 12, 14, 10, 0, 0, DateTimeKind.Utc);

    private sealed class FixedTimeProvider(DateTime utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(utcNow, TimeSpan.Zero);
    }

    private sealed class TestCurrentUser(Guid? userId) : Renmei.Application.Abstractions.ICurrentUser
    {
        public Guid? UserId => userId;
        public string? IpAddress => "127.0.0.1";
    }

    private static async Task<(ApplicationDbContext Db, User Learner, PlacementService Placement, DailyQueueService Queue)> CreateFixtureAsync(
        string? dbName = null,
        bool seedSampleKanjiAcrossAllLevels = true)
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(dbName ?? $"placement-service-{Guid.NewGuid()}")
            .Options;

        var db = new ApplicationDbContext(options);
        await db.Database.EnsureCreatedAsync();

        var learner = new User("learner@renmei.vn", "hashed-pw", "Học Viên", FixedUtc, emailConfirmed: true);
        learner.AddRole(RoleIds.User);
        db.Users.Add(learner);

        if (seedSampleKanjiAcrossAllLevels)
        {
            var sampleChars = new (int Level, string[] Chars)[]
            {
                (5, ["日", "月", "火"]),
                (4, ["経", "験", "特"]),
                (3, ["影", "響", "確"]),
                (2, ["妥", "協", "矛"]),
                (1, ["曖", "昧", "網"])
            };

            foreach (var (level, chars) in sampleChars)
            {
                foreach (var ch in chars)
                {
                    var k = new Kanji(ch, level, 1, null, FixedUtc);
                    k.ReplaceReadings([new KanjiReading(0, ReadingType.On, "オン", "on", true, 0)]);
                    k.ReplaceMeanings([new KanjiMeaning(0, MeaningType.HanViet, "nghĩa", true, 0)]);
                    k.ReplaceExampleWords([new ExampleWord(0, ch, "よみ", "ví dụ", 1, level, null, 0, "例文です。")]);
                    typeof(Kanji).GetProperty(nameof(Kanji.Status))!.SetValue(k, KanjiStatus.Published);
                    db.Kanji.Add(k);
                }
            }
        }

        await db.SaveChangesAsync();

        var clock = new FixedTimeProvider(FixedUtc);
        var currentUser = new TestCurrentUser(learner.Id);
        var queueService = new DailyQueueService(db, currentUser, NullLogger<DailyQueueService>.Instance, clock);
        var placementService = new PlacementService(db, currentUser, queueService, NullLogger<PlacementService>.Instance, clock);

        return (db, learner, placementService, queueService);
    }

    [Fact]
    [Trait("Requirement", "FR-002")]
    public async Task StartAttemptAsync_returns_25_fixed_seeded_questions_and_abandons_previous_open_attempt()
    {
        var (db, learner, placement, _) = await CreateFixtureAsync();
        await using var _ = db;

        var first = await placement.StartAttemptAsync();
        Assert.True(first.IsSuccess);
        Assert.Equal(25, first.Value!.Questions.Count);
        Assert.All(first.Value.Questions, q => Assert.Equal(4, q.Options.Count));

        // Bắt đầu lần thứ 2 khi lần 1 chưa nộp -> lần 1 chuyển sang Abandoned, bộ 25 câu vẫn cố định y hệt
        var second = await placement.StartAttemptAsync();
        Assert.True(second.IsSuccess);
        Assert.NotEqual(first.Value.AttemptId, second.Value!.AttemptId);
        Assert.Equal(
            first.Value.Questions.Select(q => q.Id),
            second.Value.Questions.Select(q => q.Id));

        var firstEntity = await db.PlacementAttempts.SingleAsync(a => a.Id == first.Value.AttemptId);
        var secondEntity = await db.PlacementAttempts.SingleAsync(a => a.Id == second.Value.AttemptId);
        Assert.Equal(PlacementAttemptStatus.Abandoned, firstEntity.Status);
        Assert.Equal(PlacementAttemptStatus.InProgress, secondEntity.Status);
        Assert.Equal(learner.Id, secondEntity.UserId);
    }

    [Fact]
    [Trait("Requirement", "FR-002")]
    [Trait("Requirement", "NFR-005")]
    public async Task SubmitAttemptAsync_returns_non_official_suggested_level_without_overwriting_User_CurrentLevel()
    {
        var (db, learner, placement, _) = await CreateFixtureAsync();
        await using var _ = db;

        var started = await placement.StartAttemptAsync();
        Assert.True(started.IsSuccess);

        // Trả lời đúng toàn bộ câu N5 (5) và N4 (4), trả lời sai N3..N1 -> kỳ vọng điểm 10/25, gợi ý N3 (3)
        var correctOptionsByQuestion = await db.PlacementOptions
            .AsNoTracking()
            .ToListAsync();

        var answers = started.Value!.Questions
            .Select(q =>
            {
                var shouldAnswerRight = q.Level is 5 or 4;
                var picked = correctOptionsByQuestion
                    .First(o => o.QuestionId == q.Id && o.IsCorrect == shouldAnswerRight);
                return new PlacementAnswerItemRequest(q.Id, picked.Id);
            })
            .ToList();

        var submitted = await placement.SubmitAttemptAsync(
            started.Value.AttemptId,
            new PlacementSubmitRequest(answers));

        Assert.True(submitted.IsSuccess);
        Assert.Equal(10, submitted.Value!.Score);
        Assert.Equal(25, submitted.Value.Total);
        Assert.Equal(3, submitted.Value.SuggestedLevel);
        Assert.False(submitted.Value.IsOfficialAssessment);
        Assert.Contains("điểm bắt đầu gợi ý", submitted.Value.Note, StringComparison.OrdinalIgnoreCase);

        // QUAN TRỌNG: Kết quả test không tự ý khóa cứng hay ghi đè User.CurrentLevel
        var reloadedUser = await db.Users.AsNoTracking().SingleAsync(u => u.Id == learner.Id);
        Assert.Null(reloadedUser.CurrentLevel);

        var completedAttempt = await db.PlacementAttempts
            .Include(a => a.Answers)
            .SingleAsync(a => a.Id == started.Value.AttemptId);
        Assert.Equal(PlacementAttemptStatus.Completed, completedAttempt.Status);
        Assert.Equal(10, completedAttempt.CorrectCount);
        Assert.Equal(40.0, completedAttempt.ScorePercentage);
        Assert.Equal(3, completedAttempt.SuggestedLevel);
        Assert.Equal(25, completedAttempt.Answers.Count);

        // Nộp lại cùng attempt -> 409 AttemptNotInProgress
        var duplicateSubmit = await placement.SubmitAttemptAsync(
            started.Value.AttemptId,
            new PlacementSubmitRequest(answers));
        Assert.False(duplicateSubmit.IsSuccess);
        Assert.Equal(PlacementError.AttemptNotInProgress, duplicateSubmit.Error);
    }

    [Fact]
    [Trait("Requirement", "FR-002")]
    [Trait("Requirement", "NFR-005")]
    public async Task Learner_can_freely_choose_any_starting_level_N5_to_N1_overriding_suggestion_or_skip_directly_to_N5()
    {
        var (db, learner, placement, queue) = await CreateFixtureAsync();
        await using var _ = db;

        // 1. Bỏ qua bài test -> mặc định N5 (5) và khởi tạo ngay hàng đợi thẻ mới N5 (FR-002 AC-02)
        var openAttempt = await placement.StartAttemptAsync();
        var skipped = await placement.SkipPlacementAsync();
        Assert.True(skipped.IsSuccess);
        Assert.Equal(5, skipped.Value!.CurrentLevel);

        var abandoned = await db.PlacementAttempts.SingleAsync(a => a.Id == openAttempt.Value!.AttemptId);
        Assert.Equal(PlacementAttemptStatus.Abandoned, abandoned.Status);

        var n5Queue = await queue.GetTodayQueueAsync();
        Assert.All(n5Queue.Value!.Items, item => Assert.Equal(5, item.Kanji.JlptLevel));

        // 2. Người học tự chọn sang bất kỳ level N5..N1 (ví dụ N2 = 2, sau đó N1 = 1) mà không bị ràng buộc bởi gợi ý (FR-002 AC-03)
        foreach (var level in new[] { 4, 3, 2, 1 })
        {
            var chosen = await placement.ChooseLevelAsync(new ChooseLevelRequest(level));
            Assert.True(chosen.IsSuccess);
            Assert.Equal(level, chosen.Value!.CurrentLevel);

            var updatedQueue = await queue.GetTodayQueueAsync();
            Assert.True(updatedQueue.IsSuccess);
            Assert.Contains(updatedQueue.Value!.Items, item => item.Kanji.JlptLevel == level);
        }

        // Level ngoài khoảng 1..5 -> từ chối InvalidInput
        var invalidLow = await placement.ChooseLevelAsync(new ChooseLevelRequest(0));
        var invalidHigh = await placement.ChooseLevelAsync(new ChooseLevelRequest(6));
        Assert.Equal(PlacementError.InvalidInput, invalidLow.Error);
        Assert.Equal(PlacementError.InvalidInput, invalidHigh.Error);

        var finalUser = await db.Users.AsNoTracking().SingleAsync(u => u.Id == learner.Id);
        Assert.Equal(1, finalUser.CurrentLevel);
    }

    [Fact]
    [Trait("Requirement", "FR-002")]
    public async Task PlacementService_handles_forbidden_not_found_and_insufficient_bank_gracefully()
    {
        var (db, _, placement, queue) = await CreateFixtureAsync();
        await using var _ = db;

        var started = await placement.StartAttemptAsync();
        Assert.True(started.IsSuccess);

        // Người dùng khác không được nộp bài thi của người này -> AttemptForbidden
        var otherUser = new User("other@renmei.vn", "hash", "Người Khác", FixedUtc, true);
        otherUser.AddRole(RoleIds.User);
        db.Users.Add(otherUser);
        await db.SaveChangesAsync();

        var otherPlacement = new PlacementService(
            db,
            new TestCurrentUser(otherUser.Id),
            queue,
            NullLogger<PlacementService>.Instance,
            new FixedTimeProvider(FixedUtc));

        var forbidden = await otherPlacement.SubmitAttemptAsync(
            started.Value!.AttemptId,
            new PlacementSubmitRequest([]));
        Assert.Equal(PlacementError.AttemptForbidden, forbidden.Error);

        // Attempt không tồn tại -> AttemptNotFound
        var missing = await placement.SubmitAttemptAsync(Guid.NewGuid(), new PlacementSubmitRequest([]));
        Assert.Equal(PlacementError.AttemptNotFound, missing.Error);

        // Vô hiệu hóa câu hỏi khiến ngân hàng còn dưới 20 câu -> QuestionBankNotReady
        var toDeactivate = await db.PlacementQuestions.Take(10).ToListAsync();
        foreach (var q in toDeactivate)
        {
            q.SetActive(false);
        }
        await db.SaveChangesAsync();

        var bankNotReady = await otherPlacement.StartAttemptAsync();
        Assert.Equal(PlacementError.QuestionBankNotReady, bankNotReady.Error);
    }

    [Fact]
    [Trait("Requirement", "FR-002")]
    [Trait("Requirement", "NFR-005")]
    public async Task SkipPlacement_and_ChooseLevel_work_without_question_bank_and_preserve_reviewed_cards_while_replacing_untouched_cards()
    {
        var (db, learner, placement, queue) = await CreateFixtureAsync();
        await using var _ = db;

        var clock = new FixedTimeProvider(FixedUtc);
        var currentUser = new TestCurrentUser(learner.Id);
        var sm2 = new Sm2EngineService(db, currentUser, NullLogger<Sm2EngineService>.Instance, clock);

        // 1. Tắt toàn bộ ngân hàng câu hỏi Placement -> StartAttempt bị chặn 409,
        // nhưng "Tôi đã biết trình độ" và "Bỏ qua (N5)" vẫn hoạt động hoàn toàn tự do không rào cản (NFR-005.1)
        foreach (var q in await db.PlacementQuestions.ToListAsync())
        {
            q.SetActive(false);
        }
        await db.SaveChangesAsync();

        var blockedAttempt = await placement.StartAttemptAsync();
        Assert.Equal(PlacementError.QuestionBankNotReady, blockedAttempt.Error);

        // 2. Học viên chọn "Tôi đã biết trình độ" -> N3 (3) ngay lập tức mà không cần làm test (FR-002 AC-03)
        var chooseN3 = await placement.ChooseLevelAsync(new ChooseLevelRequest(3));
        Assert.True(chooseN3.IsSuccess);
        Assert.Equal(3, chooseN3.Value!.CurrentLevel);

        var queueAfterN3 = await queue.GetTodayQueueAsync();
        Assert.True(queueAfterN3.IsSuccess);
        Assert.Contains(queueAfterN3.Value!.Items, i => i.Kanji.JlptLevel == 3);
        Assert.All(queueAfterN3.Value.Items, i => Assert.True(i.Kanji.JlptLevel >= 3));

        // 3. Học viên ôn tập thật 1 chữ N3 (ghi vào ReviewLogs), các thẻ N3/N4 còn lại chưa chạm tới (untouched)
        var reviewedN3KanjiId = queueAfterN3.Value.Items.First(i => i.Kanji.JlptLevel == 3).KanjiId;
        var reviewRes = await sm2.SubmitReviewAsync(
            new ReviewRequest(Guid.NewGuid(), reviewedN3KanjiId, ReviewQuality.ButtonGood, TimeTakenMs: 900));
        Assert.True(reviewRes.IsSuccess);

        // 4. Học viên bấm "Bỏ qua / Bắt đầu từ đầu" -> đặt về N5 (5), xóa sạch các thẻ N3/N4 chưa học để thay bằng thẻ mới N5,
        // NHƯNG bảo toàn tuyệt đối chữ N3 đã có lịch sử ôn tập thật trong UserKanjiProgress & ReviewLogs (FR-002 AC-02)
        var skipToN5 = await placement.SkipPlacementAsync();
        Assert.True(skipToN5.IsSuccess);
        Assert.Equal(5, skipToN5.Value!.CurrentLevel);

        var preservedProgress = await db.UserKanjiProgress
            .AsNoTracking()
            .SingleOrDefaultAsync(p => p.UserId == learner.Id && p.KanjiId == reviewedN3KanjiId);
        Assert.NotNull(preservedProgress);
        Assert.Equal(1, preservedProgress.Repetitions);
        Assert.Equal(1, await db.ReviewLogs.CountAsync(r => r.UserId == learner.Id && r.KanjiId == reviewedN3KanjiId));

        var remainingProgressLevels = await db.UserKanjiProgress
            .AsNoTracking()
            .Where(p => p.UserId == learner.Id && p.KanjiId != reviewedN3KanjiId)
            .Join(db.Kanji.AsNoTracking(), p => p.KanjiId, k => k.Id, (_, k) => k.JlptLevel)
            .ToListAsync();
        Assert.NotEmpty(remainingProgressLevels);
        Assert.All(remainingProgressLevels, lvl => Assert.Equal(5, lvl));

        // 5. Khi tài khoản bị khóa (Locked), cả SkipPlacementAsync lẫn ChooseLevelAsync đều từ chối Unauthorized
        learner.UpdateStatusByAdmin(UserStatus.Locked, Guid.NewGuid());
        await db.SaveChangesAsync();

        var lockedSkip = await placement.SkipPlacementAsync();
        var lockedChoose = await placement.ChooseLevelAsync(new ChooseLevelRequest(4));
        Assert.Equal(PlacementError.Unauthorized, lockedSkip.Error);
        Assert.Equal(PlacementError.Unauthorized, lockedChoose.Error);
    }

    [Fact]
    [Trait("Requirement", "FR-002")]
    public async Task ReSelecting_same_level_replaces_untouched_fallback_cards_when_new_target_level_Kanji_become_available()
    {
        var (db, learner, placement, queue) = await CreateFixtureAsync(seedSampleKanjiAcrossAllLevels: false);
        await using var _ = db;

        // Ban đầu chỉ có 3 chữ N5 Published, chưa có chữ N3 nào Published
        foreach (var ch in new[] { "日", "月", "火" })
        {
            var k5 = new Kanji(ch, 5, 1, null, FixedUtc);
            typeof(Kanji).GetProperty(nameof(Kanji.Status))!.SetValue(k5, KanjiStatus.Published);
            db.Kanji.Add(k5);
        }
        await db.SaveChangesAsync();

        learner.SetDailyNewCardGoal(3);
        await db.SaveChangesAsync();

        // Học viên chọn N3 (3): do chưa có chữ N3 nên hàng đợi tạm thời nạp 3 chữ N5 dự phòng
        var firstChoose = await placement.ChooseLevelAsync(new ChooseLevelRequest(3));
        Assert.True(firstChoose.IsSuccess);
        var fallbackQueue = await queue.GetTodayQueueAsync();
        Assert.Equal([5, 5, 5], fallbackQueue.Value!.Items.Select(i => i.Kanji.JlptLevel));

        // Admin vừa xuất bản 3 chữ N3 mới -> học viên xác nhận lại "Tôi đã biết trình độ: N3" (PUT /api/v1/me/level { level: 3 })
        foreach (var ch in new[] { "影", "響", "確" })
        {
            var k3 = new Kanji(ch, 3, 1, null, FixedUtc);
            typeof(Kanji).GetProperty(nameof(Kanji.Status))!.SetValue(k3, KanjiStatus.Published);
            db.Kanji.Add(k3);
        }
        await db.SaveChangesAsync();

        var reChooseN3 = await placement.ChooseLevelAsync(new ChooseLevelRequest(3));
        Assert.True(reChooseN3.IsSuccess);

        var refreshedQueue = await queue.GetTodayQueueAsync();
        Assert.Equal([3, 3, 3], refreshedQueue.Value!.Items.Select(i => i.Kanji.JlptLevel));
    }
}
