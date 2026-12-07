using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Renmei.Domain.Content;
using Renmei.Domain.Learning;
using Renmei.Domain.Users;

namespace Renmei.Infrastructure.Persistence.Configurations;

public sealed class ReviewLogConfiguration : IEntityTypeConfiguration<ReviewLog>
{
    public void Configure(EntityTypeBuilder<ReviewLog> b)
    {
        b.ToTable("ReviewLogs", t =>
        {
            t.HasCheckConstraint("CK_ReviewLogs_ClientEventId", "[ClientEventId] <> '00000000-0000-0000-0000-000000000000'");
            t.HasCheckConstraint("CK_ReviewLogs_Rating", "[Rating] BETWEEN 0 AND 5");
            t.HasCheckConstraint("CK_ReviewLogs_EaseFactor", "[PrevEase] >= 1.3 AND [NewEase] >= 1.3");
            t.HasCheckConstraint("CK_ReviewLogs_Interval", "[PrevInterval] >= 0 AND [NewInterval] >= 0");
            t.HasCheckConstraint("CK_ReviewLogs_TimeTakenMs", "[TimeTakenMs] IS NULL OR [TimeTakenMs] >= 0");
        });

        b.HasKey(x => x.Id);
        b.Property(x => x.Id).ValueGeneratedOnAdd();
        b.Property(x => x.ClientEventId).IsRequired();
        b.Property(x => x.PrevEase).HasColumnType("float");
        b.Property(x => x.NewEase).HasColumnType("float");
        b.Property(x => x.ReviewedAt).HasColumnType("datetime2").HasDefaultValueSql("SYSUTCDATETIME()");

        b.HasIndex(x => x.ClientEventId).IsUnique();
        b.HasIndex(x => new { x.UserId, x.ReviewedAt });

        b.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Kanji>().WithMany().HasForeignKey(x => x.KanjiId).OnDelete(DeleteBehavior.Restrict);
    }
}
