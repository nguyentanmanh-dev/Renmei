using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace Renmei.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AlignR1SchemaRevisionsAndMedia : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Users_Email",
                table: "Users");

            migrationBuilder.RenameColumn(
                name: "StrokeOrderGifUrl",
                table: "Kanji",
                newName: "StrokeOrderAnimationUrl");

            migrationBuilder.AddColumn<DateTime>(
                name: "CreatedAt",
                table: "RefreshTokens",
                type: "datetime2",
                nullable: false,
                defaultValue: new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified));

            migrationBuilder.AddColumn<string>(
                name: "CreatedByIp",
                table: "RefreshTokens",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DeviceInfo",
                table: "RefreshTokens",
                type: "nvarchar(255)",
                maxLength: 255,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ReplacedByTokenHash",
                table: "RefreshTokens",
                type: "nvarchar(128)",
                maxLength: 128,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "RevokedByIp",
                table: "RefreshTokens",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "RevokedReason",
                table: "RefreshTokens",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "TokenFamilyId",
                table: "RefreshTokens",
                type: "uniqueidentifier",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.AlterColumn<string>(
                name: "Text",
                table: "KanjiMeanings",
                type: "nvarchar(300)",
                maxLength: 300,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(200)",
                oldMaxLength: 200);

            migrationBuilder.AddColumn<string>(
                name: "Language",
                table: "KanjiMeanings",
                type: "nvarchar(10)",
                maxLength: 10,
                nullable: false,
                defaultValue: "vi");

            migrationBuilder.AddColumn<DateTime>(
                name: "CreatedAt",
                table: "Kanji",
                type: "datetime2",
                nullable: false,
                defaultValue: new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified));

            migrationBuilder.AddColumn<DateTime>(
                name: "UpdatedAt",
                table: "Kanji",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Version",
                table: "Kanji",
                type: "int",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.AlterColumn<string>(
                name: "Word",
                table: "ExampleWords",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(50)",
                oldMaxLength: 50);

            migrationBuilder.AddColumn<string>(
                name: "SentenceJa",
                table: "ExampleWords",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "Name",
                table: "ContentSources",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(100)",
                oldMaxLength: 100);

            migrationBuilder.AlterColumn<string>(
                name: "AttributionText",
                table: "ContentSources",
                type: "nvarchar(max)",
                nullable: true,
                oldClrType: typeof(string),
                oldType: "nvarchar(500)",
                oldMaxLength: 500,
                oldNullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "CreatedAt",
                table: "ContentSources",
                type: "datetime2",
                nullable: false,
                defaultValue: new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified));

            migrationBuilder.AddColumn<string>(
                name: "Usage",
                table: "ContentSources",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: false,
                defaultValue: "general");

            migrationBuilder.CreateTable(
                name: "KanjiRevisions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    KanjiId = table.Column<int>(type: "int", nullable: false),
                    Version = table.Column<int>(type: "int", nullable: false),
                    ContentJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    CreatedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_KanjiRevisions", x => x.Id);
                    table.CheckConstraint("CK_KanjiRevisions_Version", "[Version] >= 1");
                    table.ForeignKey(
                        name: "FK_KanjiRevisions_Kanji_KanjiId",
                        column: x => x.KanjiId,
                        principalTable: "Kanji",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_KanjiRevisions_Users_CreatedBy",
                        column: x => x.CreatedBy,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.InsertData(
                table: "ContentSources",
                columns: new[] { "Id", "AttributionText", "CreatedAt", "License", "LicenseCheckedAt", "LicenseUrl", "Name", "Url", "Usage" },
                values: new object[,]
                {
                    { 1, "Ứng dụng này dùng dữ liệu KANJIDIC2, tài sản của Electronic Dictionary Research and Development Group, theo giấy phép CC BY-SA 4.0.", new DateTime(2026, 11, 14, 0, 0, 0, 0, DateTimeKind.Utc), "CC BY-SA 4.0", new DateTime(2026, 11, 14, 0, 0, 0, 0, DateTimeKind.Utc), "https://creativecommons.org/licenses/by-sa/4.0/", "KANJIDIC2", "https://www.edrdg.org/wiki/index.php/KANJIDIC_Project", "kanji-core, readings, meanings-en, stroke-count, radical, grade, freq, han-viet-reference, jlpt-reference" },
                    { 2, "Hoạt ảnh nét viết và âm thanh từ Kanji alive, CC BY 4.0", new DateTime(2026, 11, 14, 0, 0, 0, 0, DateTimeKind.Utc), "CC BY 4.0", new DateTime(2026, 11, 13, 0, 0, 0, 0, DateTimeKind.Utc), "https://creativecommons.org/licenses/by/4.0/", "Kanji alive", "https://github.com/kanjialive/kanji-data-media", "stroke-animation, example-audio" },
                    { 3, "Dữ liệu nét viết từ KanjiVG, © Ulrich Apel, CC BY-SA 3.0, kanjivg.tagaini.net", new DateTime(2026, 11, 14, 0, 0, 0, 0, DateTimeKind.Utc), "CC BY-SA 3.0", new DateTime(2026, 11, 13, 0, 0, 0, 0, DateTimeKind.Utc), "https://creativecommons.org/licenses/by-sa/3.0/", "KanjiVG", "https://kanjivg.tagaini.net", "stroke-svg" },
                    { 4, "Các câu ví dụ lấy từ Tatoeba, theo CC BY 2.0 FR, mỗi câu ghi mã câu và người đóng góp.", new DateTime(2026, 11, 14, 0, 0, 0, 0, DateTimeKind.Utc), "CC BY 2.0 FR", new DateTime(2026, 11, 14, 0, 0, 0, 0, DateTimeKind.Utc), "https://creativecommons.org/licenses/by/2.0/fr/", "Tatoeba", "https://tatoeba.org", "example-sentence" },
                    { 5, "Danh sách Kanji theo cấp JLPT từ tài nguyên của Jonathan Waller. Đây là danh sách không chính thức.", new DateTime(2026, 11, 14, 0, 0, 0, 0, DateTimeKind.Utc), "chưa xác định", null, null, "Danh sách cấp độ JLPT - tanos.co.uk", "https://www.tanos.co.uk/jlpt/skills/kanji/", "jlpt-level" },
                    { 6, "Hình minh họa gợi nhớ Kanji do Nguyễn Tấn Mạnh biên soạn", new DateTime(2026, 11, 14, 0, 0, 0, 0, DateTimeKind.Utc), "Chủ sở hữu ứng dụng Renmei giữ toàn quyền", new DateTime(2026, 11, 13, 0, 0, 0, 0, DateTimeKind.Utc), null, "Hình minh họa tự biên soạn", null, "mnemonic-image, mnemonic-text, meanings-vi, examples" }
                });

            migrationBuilder.CreateIndex(
                name: "IX_Users_Email",
                table: "Users",
                column: "Email",
                unique: true,
                filter: "[DeletedAt] IS NULL");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Users_DailyNewCardGoal",
                table: "Users",
                sql: "[DailyNewCardGoal] BETWEEN 1 AND 100");

            migrationBuilder.CreateIndex(
                name: "IX_RefreshTokens_TokenFamilyId",
                table: "RefreshTokens",
                column: "TokenFamilyId");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Kanji_Status",
                table: "Kanji",
                sql: "[Status] IN ('Draft', 'InReview', 'Published', 'Archived')");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Kanji_Version",
                table: "Kanji",
                sql: "[Version] >= 1");

            migrationBuilder.CreateIndex(
                name: "IX_KanjiRevisions_CreatedBy",
                table: "KanjiRevisions",
                column: "CreatedBy");

            migrationBuilder.CreateIndex(
                name: "IX_KanjiRevisions_KanjiId_Version",
                table: "KanjiRevisions",
                columns: new[] { "KanjiId", "Version" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "KanjiRevisions");

            migrationBuilder.DropIndex(
                name: "IX_Users_Email",
                table: "Users");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Users_DailyNewCardGoal",
                table: "Users");

            migrationBuilder.DropIndex(
                name: "IX_RefreshTokens_TokenFamilyId",
                table: "RefreshTokens");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Kanji_Status",
                table: "Kanji");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Kanji_Version",
                table: "Kanji");

            migrationBuilder.DeleteData(
                table: "ContentSources",
                keyColumn: "Id",
                keyValue: 1);

            migrationBuilder.DeleteData(
                table: "ContentSources",
                keyColumn: "Id",
                keyValue: 2);

            migrationBuilder.DeleteData(
                table: "ContentSources",
                keyColumn: "Id",
                keyValue: 3);

            migrationBuilder.DeleteData(
                table: "ContentSources",
                keyColumn: "Id",
                keyValue: 4);

            migrationBuilder.DeleteData(
                table: "ContentSources",
                keyColumn: "Id",
                keyValue: 5);

            migrationBuilder.DeleteData(
                table: "ContentSources",
                keyColumn: "Id",
                keyValue: 6);

            migrationBuilder.DropColumn(
                name: "CreatedAt",
                table: "RefreshTokens");

            migrationBuilder.DropColumn(
                name: "CreatedByIp",
                table: "RefreshTokens");

            migrationBuilder.DropColumn(
                name: "DeviceInfo",
                table: "RefreshTokens");

            migrationBuilder.DropColumn(
                name: "ReplacedByTokenHash",
                table: "RefreshTokens");

            migrationBuilder.DropColumn(
                name: "RevokedByIp",
                table: "RefreshTokens");

            migrationBuilder.DropColumn(
                name: "RevokedReason",
                table: "RefreshTokens");

            migrationBuilder.DropColumn(
                name: "TokenFamilyId",
                table: "RefreshTokens");

            migrationBuilder.DropColumn(
                name: "Language",
                table: "KanjiMeanings");

            migrationBuilder.DropColumn(
                name: "CreatedAt",
                table: "Kanji");

            migrationBuilder.DropColumn(
                name: "UpdatedAt",
                table: "Kanji");

            migrationBuilder.DropColumn(
                name: "Version",
                table: "Kanji");

            migrationBuilder.DropColumn(
                name: "SentenceJa",
                table: "ExampleWords");

            migrationBuilder.DropColumn(
                name: "CreatedAt",
                table: "ContentSources");

            migrationBuilder.DropColumn(
                name: "Usage",
                table: "ContentSources");

            migrationBuilder.RenameColumn(
                name: "StrokeOrderAnimationUrl",
                table: "Kanji",
                newName: "StrokeOrderGifUrl");

            migrationBuilder.AlterColumn<string>(
                name: "Text",
                table: "KanjiMeanings",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(300)",
                oldMaxLength: 300);

            migrationBuilder.AlterColumn<string>(
                name: "Word",
                table: "ExampleWords",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(100)",
                oldMaxLength: 100);

            migrationBuilder.AlterColumn<string>(
                name: "Name",
                table: "ContentSources",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(200)",
                oldMaxLength: 200);

            migrationBuilder.AlterColumn<string>(
                name: "AttributionText",
                table: "ContentSources",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "nvarchar(max)",
                oldNullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Users_Email",
                table: "Users",
                column: "Email",
                unique: true);
        }
    }
}
