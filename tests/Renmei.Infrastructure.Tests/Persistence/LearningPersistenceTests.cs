using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Renmei.Domain.Learning;
using Renmei.Domain.Placement;
using Renmei.Infrastructure.Persistence;

namespace Renmei.Infrastructure.Tests.Persistence;

public sealed class LearningPersistenceTests
{
    private static readonly DateOnly StudyDate = new(2026, 12, 7);
    private static readonly DateTime ReviewedAtUtc = new(2026, 12, 7, 14, 0, 0, DateTimeKind.Utc);

    [Fact]
    [Trait("Requirement", "FR-003")]
    [Trait("Requirement", "NFR-003")]
    public void Relational_model_has_no_pending_migration_changes_and_configures_ClientEventId_uniqueness_and_check_constraints()
    {
        var sqlOptions = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlServer("Server=(localdb)\\mssqllocaldb;Database=RenmeiModelMetadataVerify;Trusted_Connection=True;")
            .Options;

        using var db = new ApplicationDbContext(sqlOptions);

        // Đảm bảo ModelSnapshot và toàn bộ Migrations khớp 100% với cấu hình Fluent API hiện tại
        Assert.False(db.Database.HasPendingModelChanges());

        var designModel = db.GetService<IDesignTimeModel>().Model;

        var progressEntity = designModel.FindEntityType(typeof(UserKanjiProgress));
        Assert.NotNull(progressEntity);
        Assert.Equal("UserKanjiProgress", progressEntity.GetTableName());
        Assert.Equal(["UserId", "KanjiId"], progressEntity.FindPrimaryKey()!.Properties.Select(p => p.Name));
        Assert.Equal("date", progressEntity.FindProperty(nameof(UserKanjiProgress.DueDate))!.GetColumnType());
        Assert.Equal("datetime2", progressEntity.FindProperty(nameof(UserKanjiProgress.LastReviewedAt))!.GetColumnType());

        var progressChecks = progressEntity.GetCheckConstraints().Select(c => c.Name).ToHashSet(StringComparer.Ordinal);
        Assert.Contains("CK_UserKanjiProgress_EaseFactor", progressChecks);
        Assert.Contains("CK_UserKanjiProgress_IntervalDays", progressChecks);
        Assert.Contains("CK_UserKanjiProgress_Repetitions", progressChecks);
        Assert.Contains("CK_UserKanjiProgress_LapseCount", progressChecks);
        Assert.Contains("CK_UserKanjiProgress_State", progressChecks);

        Assert.Contains(progressEntity.GetIndexes(), ix =>
            ix.Properties.Select(p => p.Name).SequenceEqual(["UserId", "DueDate"]));
        Assert.Contains(progressEntity.GetIndexes(), ix =>
            ix.Properties.Select(p => p.Name).SequenceEqual(["UserId", "State"]));

        var reviewLogEntity = designModel.FindEntityType(typeof(ReviewLog));
        Assert.NotNull(reviewLogEntity);
        Assert.Equal("ReviewLogs", reviewLogEntity.GetTableName());
        Assert.Equal(["Id"], reviewLogEntity.FindPrimaryKey()!.Properties.Select(p => p.Name));

        // Chỉ mục duy nhất trên ClientEventId để chống gửi trùng lượt ôn offline/retry
        var clientEventIndex = Assert.Single(
            reviewLogEntity.GetIndexes(),
            ix => ix.Properties.Select(p => p.Name).SequenceEqual([nameof(ReviewLog.ClientEventId)]));
        Assert.True(clientEventIndex.IsUnique);

        Assert.Contains(reviewLogEntity.GetIndexes(), ix =>
            ix.Properties.Select(p => p.Name).SequenceEqual(["UserId", "ReviewedAt"]));

        var reviewChecks = reviewLogEntity.GetCheckConstraints().Select(c => c.Name).ToHashSet(StringComparer.Ordinal);
        Assert.Contains("CK_ReviewLogs_ClientEventId", reviewChecks);
        Assert.Contains("CK_ReviewLogs_Rating", reviewChecks);
        Assert.Contains("CK_ReviewLogs_EaseFactor", reviewChecks);
        Assert.Contains("CK_ReviewLogs_Interval", reviewChecks);
        Assert.Contains("CK_ReviewLogs_TimeTakenMs", reviewChecks);

        Assert.All(reviewLogEntity.GetForeignKeys(), fk => Assert.Equal(DeleteBehavior.Restrict, fk.DeleteBehavior));

        var dailyQueueEntity = designModel.FindEntityType(typeof(DailyQueue));
        Assert.NotNull(dailyQueueEntity);
        Assert.Equal("DailyQueues", dailyQueueEntity.GetTableName());
        Assert.Equal(["Id"], dailyQueueEntity.FindPrimaryKey()!.Properties.Select(p => p.Name));
        Assert.Equal("date", dailyQueueEntity.FindProperty(nameof(DailyQueue.Date))!.GetColumnType());
        var userDateIndex = Assert.Single(
            dailyQueueEntity.GetIndexes(),
            ix => ix.Properties.Select(p => p.Name).SequenceEqual([nameof(DailyQueue.UserId), nameof(DailyQueue.Date)]));
        Assert.True(userDateIndex.IsUnique);
        Assert.Equal("IX_DailyQueues_UserId_Date", userDateIndex.GetDatabaseName());

        var placementQuestionEntity = designModel.FindEntityType(typeof(PlacementQuestion));
        Assert.NotNull(placementQuestionEntity);
        Assert.Equal("PlacementQuestions", placementQuestionEntity.GetTableName());
        Assert.Contains(
            "CK_PlacementQuestions_JlptLevel",
            placementQuestionEntity.GetCheckConstraints().Select(c => c.Name));
        Assert.Equal(25, placementQuestionEntity.GetSeedData().Count());

        var placementOptionEntity = designModel.FindEntityType(typeof(PlacementOption));
        Assert.NotNull(placementOptionEntity);
        Assert.Equal("PlacementOptions", placementOptionEntity.GetTableName());
        Assert.Equal(100, placementOptionEntity.GetSeedData().Count());

        var placementAttemptEntity = designModel.FindEntityType(typeof(PlacementAttempt));
        Assert.NotNull(placementAttemptEntity);
        Assert.Equal("PlacementAttempts", placementAttemptEntity.GetTableName());
        var attemptChecks = placementAttemptEntity.GetCheckConstraints().Select(c => c.Name).ToHashSet(StringComparer.Ordinal);
        Assert.Contains("CK_PlacementAttempts_Status", attemptChecks);
        Assert.Contains("CK_PlacementAttempts_SuggestedLevel", attemptChecks);

        var placementAnswerEntity = designModel.FindEntityType(typeof(PlacementAttemptAnswer));
        Assert.NotNull(placementAnswerEntity);
        Assert.Equal("PlacementAttemptAnswers", placementAnswerEntity.GetTableName());
        var attemptQuestionIx = Assert.Single(
            placementAnswerEntity.GetIndexes(),
            ix => ix.Properties.Select(p => p.Name).SequenceEqual([nameof(PlacementAttemptAnswer.AttemptId), nameof(PlacementAttemptAnswer.QuestionId)]));
        Assert.True(attemptQuestionIx.IsUnique);
        Assert.Equal("IX_PlacementAttemptAnswers_AttemptId_QuestionId", attemptQuestionIx.GetDatabaseName());
    }

    [Fact]
    [Trait("Requirement", "FR-003")]
    [Trait("Requirement", "NFR-003")]
    public async Task ApplicationDbContext_persists_UserKanjiProgress_and_enforces_append_only_immutability_on_ReviewLogs()
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase($"learning-persistence-{Guid.NewGuid()}")
            .Options;

        var userId = Guid.NewGuid();
        var clientEventId = Guid.NewGuid();
        long savedLogId;

        await using (var writeDb = new ApplicationDbContext(options))
        {
            var progress = new UserKanjiProgress(userId, kanjiId: 1);
            var reviewLog = progress.RecordReview(clientEventId, ReviewQuality.ButtonGood, 1100, StudyDate, ReviewedAtUtc);

            writeDb.UserKanjiProgress.Add(progress);
            writeDb.ReviewLogs.Add(reviewLog);
            await writeDb.SaveChangesAsync();

            savedLogId = reviewLog.Id;
        }

        // Cập nhật UserKanjiProgress ở lượt ôn tiếp theo hợp lệ, nhưng mọi thao tác sửa/xóa ReviewLogs đã lưu đều bị chặn
        await using (var nextReviewDb = new ApplicationDbContext(options))
        {
            var trackedProgress = await nextReviewDb.UserKanjiProgress.SingleAsync(p => p.UserId == userId && p.KanjiId == 1);
            var secondLog = trackedProgress.RecordReview(
                Guid.NewGuid(),
                ReviewQuality.ButtonEasy,
                850,
                StudyDate.AddDays(1),
                ReviewedAtUtc.AddDays(1));

            nextReviewDb.ReviewLogs.Add(secondLog);
            await nextReviewDb.SaveChangesAsync();
        }

        await using (var mutateLogDb = new ApplicationDbContext(options))
        {
            var existingLog = await mutateLogDb.ReviewLogs.SingleAsync(r => r.Id == savedLogId);
            mutateLogDb.MarkAsModified(existingLog);

            await Assert.ThrowsAsync<InvalidOperationException>(() => mutateLogDb.SaveChangesAsync());
            Assert.Throws<InvalidOperationException>(() => mutateLogDb.SaveChanges());
        }

        await using (var deleteLogDb = new ApplicationDbContext(options))
        {
            var existingLog = await deleteLogDb.ReviewLogs.SingleAsync(r => r.Id == savedLogId);
            deleteLogDb.ReviewLogs.Remove(existingLog);

            await Assert.ThrowsAsync<InvalidOperationException>(() => deleteLogDb.SaveChangesAsync());
            Assert.Throws<InvalidOperationException>(() => deleteLogDb.SaveChanges());
        }

        await using var verifyDb = new ApplicationDbContext(options);
        var finalProgress = await verifyDb.UserKanjiProgress.AsNoTracking().SingleAsync();
        Assert.Equal(2, finalProgress.Repetitions);
        Assert.Equal(6, finalProgress.IntervalDays);
        Assert.Equal(ReviewedAtUtc.AddDays(1), finalProgress.LastReviewedAt);

        var logs = await verifyDb.ReviewLogs.AsNoTracking().OrderBy(r => r.Id).ToListAsync();
        Assert.Equal(2, logs.Count);
        Assert.Equal(clientEventId, logs[0].ClientEventId);
        Assert.All(logs, l => Assert.Equal(DateTimeKind.Utc, l.ReviewedAt.Kind));
        Assert.Equal(DateTimeKind.Utc, finalProgress.LastReviewedAt!.Value.Kind);
    }

    [Fact]
    [Trait("Requirement", "FR-003")]
    public void UtcDateTimeMaterializationInterceptor_normalizes_Unspecified_timestamps_from_database_to_Utc()
    {
        var user = new Renmei.Domain.Users.User(
            "utc-check@renmei.vn",
            "hash",
            "UTC User",
            new DateTime(2026, 12, 16, 8, 30, 0, DateTimeKind.Utc),
            emailConfirmed: true);

        // Mô phỏng trạng thái ADO.NET SqlDataReader đọc kiểu datetime2 trả về DateTimeKind.Unspecified
        typeof(Renmei.Domain.Users.User)
            .GetProperty(nameof(Renmei.Domain.Users.User.CreatedAt))!
            .SetValue(user, new DateTime(2026, 12, 16, 8, 30, 0, DateTimeKind.Unspecified));

        Assert.Equal(DateTimeKind.Unspecified, user.CreatedAt.Kind);

        UtcDateTimeMaterializationInterceptor.NormalizeEntityDateTimesToUtc(user);

        Assert.Equal(DateTimeKind.Utc, user.CreatedAt.Kind);
        Assert.Equal(new DateTime(2026, 12, 16, 8, 30, 0, DateTimeKind.Utc), user.CreatedAt);
    }
}
