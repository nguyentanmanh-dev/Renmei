using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Renmei.Domain.Content;
using Renmei.Domain.Learning;
using Renmei.Domain.Users;

namespace Renmei.Infrastructure.Persistence.Configurations;

public sealed class UserKanjiProgressConfiguration : IEntityTypeConfiguration<UserKanjiProgress>
{
    public void Configure(EntityTypeBuilder<UserKanjiProgress> b)
    {
        b.ToTable("UserKanjiProgress", t =>
        {
            t.HasCheckConstraint("CK_UserKanjiProgress_EaseFactor", "[EaseFactor] >= 1.3");
            t.HasCheckConstraint("CK_UserKanjiProgress_IntervalDays", "[IntervalDays] >= 0");
            t.HasCheckConstraint("CK_UserKanjiProgress_Repetitions", "[Repetitions] >= 0");
            t.HasCheckConstraint("CK_UserKanjiProgress_LapseCount", "[LapseCount] >= 0");
            t.HasCheckConstraint("CK_UserKanjiProgress_State", "[State] IN ('New', 'Learning', 'Review', 'Mastered')");
        });

        b.HasKey(x => new { x.UserId, x.KanjiId });

        b.Property(x => x.EaseFactor).HasColumnType("float").HasDefaultValue(ReviewQuality.DefaultEaseFactor);
        b.Property(x => x.IntervalDays).HasDefaultValue(0);
        b.Property(x => x.Repetitions).HasDefaultValue(0);
        b.Property(x => x.LapseCount).HasDefaultValue(0);
        b.Property(x => x.DueDate).HasColumnType("date");
        b.Property(x => x.LastReviewedAt).HasColumnType("datetime2");
        b.Property(x => x.State)
            .HasConversion<string>()
            .HasMaxLength(20)
            .IsRequired()
            .HasDefaultValue(KanjiProgressState.New);
        b.Property(x => x.IsLeech).HasDefaultValue(false);

        b.HasIndex(x => new { x.UserId, x.DueDate });
        b.HasIndex(x => new { x.UserId, x.State });

        b.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne<Kanji>().WithMany().HasForeignKey(x => x.KanjiId).OnDelete(DeleteBehavior.Restrict);
    }
}
