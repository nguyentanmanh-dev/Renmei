using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Renmei.Domain.Placement;

namespace Renmei.Infrastructure.Persistence.Configurations;

public sealed class PlacementAttemptAnswerConfiguration : IEntityTypeConfiguration<PlacementAttemptAnswer>
{
    public void Configure(EntityTypeBuilder<PlacementAttemptAnswer> b)
    {
        b.ToTable("PlacementAttemptAnswers");

        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasDefaultValueSql("NEWID()");

        b.Property(x => x.IsCorrect).HasDefaultValue(false).IsRequired();
        b.Property(x => x.AnsweredAt).HasColumnType("datetime2").HasDefaultValueSql("SYSUTCDATETIME()").IsRequired();

        b.HasIndex(x => new { x.AttemptId, x.QuestionId })
            .HasDatabaseName("IX_PlacementAttemptAnswers_AttemptId_QuestionId")
            .IsUnique();

        b.HasOne<PlacementQuestion>()
            .WithMany()
            .HasForeignKey(x => x.QuestionId)
            .OnDelete(DeleteBehavior.Restrict);

        b.HasOne<PlacementOption>()
            .WithMany()
            .HasForeignKey(x => x.SelectedOptionId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
