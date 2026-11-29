using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Renmei.Domain.Users;

namespace Renmei.Infrastructure.Persistence.Configurations;

public sealed class RefreshTokenConfiguration : IEntityTypeConfiguration<RefreshToken>
{
    public void Configure(EntityTypeBuilder<RefreshToken> b)
    {
        b.ToTable("RefreshTokens");
        b.HasKey(x => x.Id);

        b.Property(x => x.TokenHash).HasMaxLength(128).IsRequired();
        b.HasIndex(x => x.TokenHash).IsUnique();

        b.Property(x => x.TokenFamilyId).IsRequired();
        b.HasIndex(x => x.TokenFamilyId);

        b.Property(x => x.ReplacedByTokenHash).HasMaxLength(128);
        b.Property(x => x.RevokedReason).HasMaxLength(100);
        b.Property(x => x.CreatedByIp).HasMaxLength(50);
        b.Property(x => x.RevokedByIp).HasMaxLength(50);
        b.Property(x => x.DeviceInfo).HasMaxLength(255);

        b.Property(x => x.ExpiresAt).HasColumnType("datetime2");
        b.Property(x => x.RevokedAt).HasColumnType("datetime2");
        b.Property(x => x.CreatedAt).HasColumnType("datetime2");

        b.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
    }
}
