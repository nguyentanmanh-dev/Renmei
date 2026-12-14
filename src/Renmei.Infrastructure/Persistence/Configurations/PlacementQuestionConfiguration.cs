using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Renmei.Domain.Content;
using Renmei.Domain.Placement;

namespace Renmei.Infrastructure.Persistence.Configurations;

public sealed class PlacementQuestionConfiguration : IEntityTypeConfiguration<PlacementQuestion>
{
    public void Configure(EntityTypeBuilder<PlacementQuestion> b)
    {
        b.ToTable("PlacementQuestions", t =>
        {
            t.HasCheckConstraint("CK_PlacementQuestions_JlptLevel", "[JlptLevel] BETWEEN 1 AND 5");
        });

        b.HasKey(x => x.Id);

        b.Property(x => x.Content).HasColumnType("nvarchar(max)").IsRequired();
        b.Property(x => x.JlptLevel).IsRequired();
        b.Property(x => x.IsActive).HasDefaultValue(true).IsRequired();

        b.HasIndex(x => new { x.IsActive, x.JlptLevel })
            .HasDatabaseName("IX_PlacementQuestions_IsActive_JlptLevel");

        b.HasOne<Kanji>()
            .WithMany()
            .HasForeignKey(x => x.KanjiId)
            .OnDelete(DeleteBehavior.SetNull);

        b.HasMany(x => x.Options)
            .WithOne()
            .HasForeignKey(o => o.QuestionId)
            .OnDelete(DeleteBehavior.Cascade);

        b.HasData(PlacementSeedData.GetQuestionSeedRows());
    }
}
