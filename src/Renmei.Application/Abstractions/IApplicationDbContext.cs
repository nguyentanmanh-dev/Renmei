using Microsoft.EntityFrameworkCore;
using Renmei.Domain.Auditing;
using Renmei.Domain.Content;
using Renmei.Domain.Learning;
using Renmei.Domain.Placement;
using Renmei.Domain.Users;

namespace Renmei.Application.Abstractions;

public interface IApplicationDbContext
{
    DbSet<User> Users { get; }
    DbSet<Role> Roles { get; }
    DbSet<UserRole> UserRoles { get; }
    DbSet<RefreshToken> RefreshTokens { get; }
    DbSet<UserToken> UserTokens { get; }
    DbSet<ContentSource> ContentSources { get; }
    DbSet<ImportBatch> ImportBatches { get; }
    DbSet<Kanji> Kanji { get; }
    DbSet<KanjiReading> KanjiReadings { get; }
    DbSet<KanjiMeaning> KanjiMeanings { get; }
    DbSet<ExampleWord> ExampleWords { get; }
    DbSet<KanjiRevision> KanjiRevisions { get; }
    DbSet<AuditLog> AuditLogs { get; }

    DbSet<DailyQueue> DailyQueues { get; }
    DbSet<UserKanjiProgress> UserKanjiProgress { get; }
    DbSet<ReviewLog> ReviewLogs { get; }
    DbSet<UserStreak> UserStreaks { get; }

    DbSet<PlacementQuestion> PlacementQuestions { get; }
    DbSet<PlacementOption> PlacementOptions { get; }
    DbSet<PlacementAttempt> PlacementAttempts { get; }
    DbSet<PlacementAttemptAnswer> PlacementAttemptAnswers { get; }

    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);

    Task<TResult> ExecuteInTransactionAsync<TResult>(
        Func<CancellationToken, Task<TResult>> operation,
        CancellationToken cancellationToken = default);

    void SetOriginalRowVersion<TEntity>(TEntity entity, byte[] rowVersion) where TEntity : class;
    void MarkAsModified<TEntity>(TEntity entity) where TEntity : class;
    void ClearChangeTracker();
}
