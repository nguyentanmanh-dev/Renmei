using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Renmei.Domain.Placement;
using Renmei.Domain.Users;

namespace Renmei.Infrastructure.Persistence.Configurations;

public sealed class PlacementAttemptConfiguration : IEntityTypeConfiguration<PlacementAttempt>
{
    public void Configure(EntityTypeBuilder<PlacementAttempt> b)
    {
        b.ToTable("PlacementAttempts", t =>
        {
            t.HasCheckConstraint(
                "CK_PlacementAttempts_Status",
                "[Status] IN ('InProgress', 'Completed', 'Abandoned')");
            t.HasCheckConstraint(
                "CK_PlacementAttempts_SuggestedLevel",
                "[SuggestedLevel] IS NULL OR [SuggestedLevel] BETWEEN 1 AND 5");
        });

        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasDefaultValueSql("NEWID()");

        b.Property(x => x.Status)
            .HasConversion<string>()
            .HasMaxLength(20)
            .HasDefaultValue(PlacementAttemptStatus.InProgress)
            .IsRequired();

        b.Property(x => x.TotalQuestions).HasDefaultValue(0).IsRequired();
        b.Property(x => x.CorrectCount).HasDefaultValue(0).IsRequired();
        b.Property(x => x.ScorePercentage).HasColumnType("float");
        b.Property(x => x.StartedAt).HasColumnType("datetime2").HasDefaultValueSql("SYSUTCDATETIME()").IsRequired();
        b.Property(x => x.CompletedAt).HasColumnType("datetime2");

        b.HasIndex(x => new { x.UserId, x.Status })
            .HasDatabaseName("IX_PlacementAttempts_UserId_Status");

        b.HasOne<User>()
            .WithMany()
            .HasForeignKey(x => x.UserId)
            .OnDelete(DeleteBehavior.Cascade);

        b.HasMany(x => x.Answers)
            .WithOne()
            .HasForeignKey(a => a.AttemptId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
