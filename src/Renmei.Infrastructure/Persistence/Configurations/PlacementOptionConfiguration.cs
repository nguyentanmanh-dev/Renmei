using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Renmei.Domain.Placement;

namespace Renmei.Infrastructure.Persistence.Configurations;

public sealed class PlacementOptionConfiguration : IEntityTypeConfiguration<PlacementOption>
{
    public void Configure(EntityTypeBuilder<PlacementOption> b)
    {
        b.ToTable("PlacementOptions");

        b.HasKey(x => x.Id);

        b.Property(x => x.OptionText).HasColumnType("nvarchar(max)").IsRequired();
        b.Property(x => x.IsCorrect).HasDefaultValue(false).IsRequired();

        b.HasData(PlacementSeedData.GetOptionSeedRows());
    }
}
