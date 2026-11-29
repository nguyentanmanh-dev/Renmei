using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Renmei.Domain.Content;
using Renmei.Domain.Users;

namespace Renmei.Infrastructure.Persistence.Configurations;

public sealed class KanjiRevisionConfiguration : IEntityTypeConfiguration<KanjiRevision>
{
    public void Configure(EntityTypeBuilder<KanjiRevision> b)
    {
        b.ToTable("KanjiRevisions", t => t.HasCheckConstraint("CK_KanjiRevisions_Version", "[Version] >= 1"));
        b.HasKey(x => x.Id);

        b.Property(x => x.Version).IsRequired();
        b.Property(x => x.ContentJson).HasColumnType("nvarchar(max)").IsRequired();
        b.Property(x => x.CreatedAt).HasColumnType("datetime2").IsRequired();

        b.HasIndex(x => new { x.KanjiId, x.Version }).IsUnique();

        b.HasOne<Kanji>().WithMany().HasForeignKey(x => x.KanjiId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne<User>().WithMany().HasForeignKey(x => x.CreatedBy).OnDelete(DeleteBehavior.Restrict);
    }
}
