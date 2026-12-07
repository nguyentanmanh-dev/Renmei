using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Renmei.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class HardenLearningProgressAndReviewLogs : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<int>(
                name: "Repetitions",
                table: "UserKanjiProgress",
                type: "int",
                nullable: false,
                defaultValue: 0,
                oldClrType: typeof(int),
                oldType: "int");

            migrationBuilder.AlterColumn<int>(
                name: "LapseCount",
                table: "UserKanjiProgress",
                type: "int",
                nullable: false,
                defaultValue: 0,
                oldClrType: typeof(int),
                oldType: "int");

            migrationBuilder.AlterColumn<bool>(
                name: "IsLeech",
                table: "UserKanjiProgress",
                type: "bit",
                nullable: false,
                defaultValue: false,
                oldClrType: typeof(bool),
                oldType: "bit");

            migrationBuilder.AlterColumn<int>(
                name: "IntervalDays",
                table: "UserKanjiProgress",
                type: "int",
                nullable: false,
                defaultValue: 0,
                oldClrType: typeof(int),
                oldType: "int");

            migrationBuilder.AddColumn<DateTime>(
                name: "LastReviewedAt",
                table: "UserKanjiProgress",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AlterColumn<DateTime>(
                name: "ReviewedAt",
                table: "ReviewLogs",
                type: "datetime2",
                nullable: false,
                defaultValueSql: "SYSUTCDATETIME()",
                oldClrType: typeof(DateTime),
                oldType: "datetime2");

            migrationBuilder.CreateIndex(
                name: "IX_UserKanjiProgress_UserId_State",
                table: "UserKanjiProgress",
                columns: new[] { "UserId", "State" });

            migrationBuilder.AddCheckConstraint(
                name: "CK_UserKanjiProgress_State",
                table: "UserKanjiProgress",
                sql: "[State] IN ('New', 'Learning', 'Review', 'Mastered')");

            migrationBuilder.AddCheckConstraint(
                name: "CK_ReviewLogs_ClientEventId",
                table: "ReviewLogs",
                sql: "[ClientEventId] <> '00000000-0000-0000-0000-000000000000'");

            migrationBuilder.AddCheckConstraint(
                name: "CK_ReviewLogs_EaseFactor",
                table: "ReviewLogs",
                sql: "[PrevEase] >= 1.3 AND [NewEase] >= 1.3");

            migrationBuilder.AddCheckConstraint(
                name: "CK_ReviewLogs_Interval",
                table: "ReviewLogs",
                sql: "[PrevInterval] >= 0 AND [NewInterval] >= 0");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_UserKanjiProgress_UserId_State",
                table: "UserKanjiProgress");

            migrationBuilder.DropCheckConstraint(
                name: "CK_UserKanjiProgress_State",
                table: "UserKanjiProgress");

            migrationBuilder.DropCheckConstraint(
                name: "CK_ReviewLogs_ClientEventId",
                table: "ReviewLogs");

            migrationBuilder.DropCheckConstraint(
                name: "CK_ReviewLogs_EaseFactor",
                table: "ReviewLogs");

            migrationBuilder.DropCheckConstraint(
                name: "CK_ReviewLogs_Interval",
                table: "ReviewLogs");

            migrationBuilder.DropColumn(
                name: "LastReviewedAt",
                table: "UserKanjiProgress");

            migrationBuilder.AlterColumn<int>(
                name: "Repetitions",
                table: "UserKanjiProgress",
                type: "int",
                nullable: false,
                oldClrType: typeof(int),
                oldType: "int",
                oldDefaultValue: 0);

            migrationBuilder.AlterColumn<int>(
                name: "LapseCount",
                table: "UserKanjiProgress",
                type: "int",
                nullable: false,
                oldClrType: typeof(int),
                oldType: "int",
                oldDefaultValue: 0);

            migrationBuilder.AlterColumn<bool>(
                name: "IsLeech",
                table: "UserKanjiProgress",
                type: "bit",
                nullable: false,
                oldClrType: typeof(bool),
                oldType: "bit",
                oldDefaultValue: false);

            migrationBuilder.AlterColumn<int>(
                name: "IntervalDays",
                table: "UserKanjiProgress",
                type: "int",
                nullable: false,
                oldClrType: typeof(int),
                oldType: "int",
                oldDefaultValue: 0);

            migrationBuilder.AlterColumn<DateTime>(
                name: "ReviewedAt",
                table: "ReviewLogs",
                type: "datetime2",
                nullable: false,
                oldClrType: typeof(DateTime),
                oldType: "datetime2",
                oldDefaultValueSql: "SYSUTCDATETIME()");
        }
    }
}
