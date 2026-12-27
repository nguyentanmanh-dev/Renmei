using Microsoft.EntityFrameworkCore;
using Renmei.Application.Abstractions;
using Renmei.Domain.Auditing;
using Renmei.Domain.Content;
using Renmei.Domain.Learning;
using Renmei.Domain.Placement;
using Renmei.Domain.Users;

namespace Renmei.Infrastructure.Persistence;

public sealed class ApplicationDbContext(DbContextOptions<ApplicationDbContext> options)
    : DbContext(options), IApplicationDbContext
{
    public DbSet<User> Users => Set<User>();
    public DbSet<Role> Roles => Set<Role>();
    public DbSet<UserRole> UserRoles => Set<UserRole>();
    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();
    public DbSet<UserToken> UserTokens => Set<UserToken>();
    public DbSet<ContentSource> ContentSources => Set<ContentSource>();
    public DbSet<ImportBatch> ImportBatches => Set<ImportBatch>();
    public DbSet<Kanji> Kanji => Set<Kanji>();
    public DbSet<KanjiReading> KanjiReadings => Set<KanjiReading>();
    public DbSet<KanjiMeaning> KanjiMeanings => Set<KanjiMeaning>();
    public DbSet<ExampleWord> ExampleWords => Set<ExampleWord>();
    public DbSet<KanjiRevision> KanjiRevisions => Set<KanjiRevision>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();

    public DbSet<DailyQueue> DailyQueues => Set<DailyQueue>();
    public DbSet<UserKanjiProgress> UserKanjiProgress => Set<UserKanjiProgress>();
    public DbSet<ReviewLog> ReviewLogs => Set<ReviewLog>();
    public DbSet<UserStreak> UserStreaks => Set<UserStreak>();

    public DbSet<PlacementQuestion> PlacementQuestions => Set<PlacementQuestion>();
    public DbSet<PlacementOption> PlacementOptions => Set<PlacementOption>();
    public DbSet<PlacementAttempt> PlacementAttempts => Set<PlacementAttempt>();
    public DbSet<PlacementAttemptAnswer> PlacementAttemptAnswers => Set<PlacementAttemptAnswer>();

    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
    {
        optionsBuilder.AddInterceptors(UtcDateTimeMaterializationInterceptor.Instance);
        base.OnConfiguring(optionsBuilder);
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(ApplicationDbContext).Assembly);
        base.OnModelCreating(modelBuilder);
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        EnforceAppendOnlyEntities();
        NormalizeTrackedDateTimesToUtc();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(
        bool acceptAllChangesOnSuccess,
        CancellationToken cancellationToken = default)
    {
        EnforceAppendOnlyEntities();
        NormalizeTrackedDateTimesToUtc();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    private void NormalizeTrackedDateTimesToUtc()
    {
        foreach (var entry in ChangeTracker.Entries())
        {
            if (entry.State is not (EntityState.Added or EntityState.Modified))
            {
                continue;
            }

            foreach (var prop in entry.Properties)
            {
                if (prop.CurrentValue is DateTime dt && dt.Kind != DateTimeKind.Utc)
                {
                    prop.CurrentValue = StudyDateResolver.NormalizeToUtc(dt);
                }
            }
        }
    }

    private void EnforceAppendOnlyEntities()
    {
        foreach (var entry in ChangeTracker.Entries<AuditLog>())
        {
            if (entry.State is EntityState.Modified or EntityState.Deleted)
            {
                throw new InvalidOperationException(
                    "AuditLogs is append-only; updating or deleting audit log entries is prohibited.");
            }
        }

        foreach (var entry in ChangeTracker.Entries<ReviewLog>())
        {
            if (entry.State is EntityState.Modified or EntityState.Deleted)
            {
                throw new InvalidOperationException(
                    "ReviewLogs is append-only; updating or deleting review log entries is prohibited.");
            }
        }

        foreach (var entry in ChangeTracker.Entries<KanjiRevision>())
        {
            if (entry.State is EntityState.Modified or EntityState.Deleted)
            {
                throw new InvalidOperationException(
                    "KanjiRevisions is append-only; updating or deleting historical revision snapshots is prohibited.");
            }
        }
    }

    public async Task<TResult> ExecuteInTransactionAsync<TResult>(
        Func<CancellationToken, Task<TResult>> operation,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(operation);

        if (!Database.IsRelational())
        {
            return await operation(cancellationToken);
        }

        var strategy = Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async ct =>
        {
            await using var tx = await Database.BeginTransactionAsync(ct);
            var result = await operation(ct);
            await tx.CommitAsync(ct);
            return result;
        }, cancellationToken);
    }

    public void SetOriginalRowVersion<TEntity>(TEntity entity, byte[] rowVersion) where TEntity : class
        => Entry(entity).Property("RowVersion").OriginalValue = rowVersion;

    public void MarkAsModified<TEntity>(TEntity entity) where TEntity : class
        => Entry(entity).State = EntityState.Modified;

    public void ClearChangeTracker()
        => ChangeTracker.Clear();
}
