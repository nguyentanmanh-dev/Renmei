using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Renmei.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddDailyQueues : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "DailyQueues",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false, defaultValueSql: "NEWID()"),
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Date = table.Column<DateOnly>(type: "date", nullable: false),
                    NewCardsCount = table.Column<int>(type: "int", nullable: false, defaultValue: 0),
                    ReviewCardsCount = table.Column<int>(type: "int", nullable: false, defaultValue: 0),
                    CompletedCount = table.Column<int>(type: "int", nullable: false, defaultValue: 0)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DailyQueues", x => x.Id);
                    table.ForeignKey(
                        name: "FK_DailyQueues_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_DailyQueues_UserId_Date",
                table: "DailyQueues",
                columns: new[] { "UserId", "Date" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "DailyQueues");
        }
    }
}
