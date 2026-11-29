using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Renmei.Domain.Content;

namespace Renmei.Infrastructure.Persistence.Configurations;

public sealed class ContentSourceConfiguration : IEntityTypeConfiguration<ContentSource>
{
    private static readonly DateTime SeedCreatedAt = new(2026, 11, 14, 0, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Checked13Nov = new(2026, 11, 13, 0, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Checked14Nov = new(2026, 11, 14, 0, 0, 0, DateTimeKind.Utc);

    public void Configure(EntityTypeBuilder<ContentSource> b)
    {
        b.ToTable("ContentSources");
        b.HasKey(x => x.Id);

        b.Property(x => x.Name).HasMaxLength(200).IsRequired();
        b.HasIndex(x => x.Name).IsUnique();

        b.Property(x => x.Usage).HasMaxLength(200).IsRequired().HasDefaultValue("general");
        b.Property(x => x.License).HasMaxLength(100).IsRequired();
        b.Property(x => x.LicenseUrl).HasMaxLength(500);
        b.Property(x => x.AttributionText).HasColumnType("nvarchar(max)");
        b.Property(x => x.Url).HasMaxLength(500);
        b.Property(x => x.LicenseCheckedAt).HasColumnType("datetime2");
        b.Property(x => x.CreatedAt).HasColumnType("datetime2");

        b.HasData(
            new
            {
                Id = 1,
                Name = "KANJIDIC2",
                Usage = "kanji-core, readings, meanings-en, stroke-count, radical, grade, freq, han-viet-reference, jlpt-reference",
                License = "CC BY-SA 4.0",
                LicenseUrl = (string?)"https://creativecommons.org/licenses/by-sa/4.0/",
                AttributionText = (string?)"Ứng dụng này dùng dữ liệu KANJIDIC2, tài sản của Electronic Dictionary Research and Development Group, theo giấy phép CC BY-SA 4.0.",
                Url = (string?)"https://www.edrdg.org/wiki/index.php/KANJIDIC_Project",
                LicenseCheckedAt = (DateTime?)Checked14Nov,
                CreatedAt = SeedCreatedAt
            },
            new
            {
                Id = 2,
                Name = "Kanji alive",
                Usage = "stroke-animation, example-audio",
                License = "CC BY 4.0",
                LicenseUrl = (string?)"https://creativecommons.org/licenses/by/4.0/",
                AttributionText = (string?)"Hoạt ảnh nét viết và âm thanh từ Kanji alive, CC BY 4.0",
                Url = (string?)"https://github.com/kanjialive/kanji-data-media",
                LicenseCheckedAt = (DateTime?)Checked13Nov,
                CreatedAt = SeedCreatedAt
            },
            new
            {
                Id = 3,
                Name = "KanjiVG",
                Usage = "stroke-svg",
                License = "CC BY-SA 3.0",
                LicenseUrl = (string?)"https://creativecommons.org/licenses/by-sa/3.0/",
                AttributionText = (string?)"Dữ liệu nét viết từ KanjiVG, © Ulrich Apel, CC BY-SA 3.0, kanjivg.tagaini.net",
                Url = (string?)"https://kanjivg.tagaini.net",
                LicenseCheckedAt = (DateTime?)Checked13Nov,
                CreatedAt = SeedCreatedAt
            },
            new
            {
                Id = 4,
                Name = "Tatoeba",
                Usage = "example-sentence",
                License = "CC BY 2.0 FR",
                LicenseUrl = (string?)"https://creativecommons.org/licenses/by/2.0/fr/",
                AttributionText = (string?)"Các câu ví dụ lấy từ Tatoeba, theo CC BY 2.0 FR, mỗi câu ghi mã câu và người đóng góp.",
                Url = (string?)"https://tatoeba.org",
                LicenseCheckedAt = (DateTime?)Checked14Nov,
                CreatedAt = SeedCreatedAt
            },
            new
            {
                Id = 5,
                Name = "Danh sách cấp độ JLPT - tanos.co.uk",
                Usage = "jlpt-level",
                License = "chưa xác định",
                LicenseUrl = (string?)null,
                AttributionText = (string?)"Danh sách Kanji theo cấp JLPT từ tài nguyên của Jonathan Waller. Đây là danh sách không chính thức.",
                Url = (string?)"https://www.tanos.co.uk/jlpt/skills/kanji/",
                LicenseCheckedAt = (DateTime?)null,
                CreatedAt = SeedCreatedAt
            },
            new
            {
                Id = 6,
                Name = "Hình minh họa tự biên soạn",
                Usage = "mnemonic-image, mnemonic-text, meanings-vi, examples",
                License = "Chủ sở hữu ứng dụng Renmei giữ toàn quyền",
                LicenseUrl = (string?)null,
                AttributionText = (string?)"Hình minh họa gợi nhớ Kanji do Nguyễn Tấn Mạnh biên soạn",
                Url = (string?)null,
                LicenseCheckedAt = (DateTime?)Checked13Nov,
                CreatedAt = SeedCreatedAt
            });
    }
}
