using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Renmei.Domain.Learning;
using Renmei.Domain.Users;

namespace Renmei.Infrastructure.Persistence.Configurations;

public sealed class DailyQueueConfiguration : IEntityTypeConfiguration<DailyQueue>
{
    public void Configure(EntityTypeBuilder<DailyQueue> b)
    {
        b.ToTable("DailyQueues");

        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasDefaultValueSql("NEWID()");
        b.Property(x => x.Date).HasColumnType("date").IsRequired();
        b.Property(x => x.NewCardsCount).HasDefaultValue(0);
        b.Property(x => x.ReviewCardsCount).HasDefaultValue(0);
        b.Property(x => x.CompletedCount).HasDefaultValue(0);

        b.HasIndex(x => new { x.UserId, x.Date })
            .HasDatabaseName("IX_DailyQueues_UserId_Date")
            .IsUnique();

        b.HasOne<User>()
            .WithMany()
            .HasForeignKey(x => x.UserId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
