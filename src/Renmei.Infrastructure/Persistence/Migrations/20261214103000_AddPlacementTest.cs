using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Renmei.Infrastructure.Persistence.Configurations;

#nullable disable

namespace Renmei.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddPlacementTest : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "PlacementAttempts",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false, defaultValueSql: "NEWID()"),
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Status = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false, defaultValue: "InProgress"),
                    TotalQuestions = table.Column<int>(type: "int", nullable: false, defaultValue: 0),
                    CorrectCount = table.Column<int>(type: "int", nullable: false, defaultValue: 0),
                    ScorePercentage = table.Column<double>(type: "float", nullable: true),
                    SuggestedLevel = table.Column<int>(type: "int", nullable: true),
                    StartedAt = table.Column<DateTime>(type: "datetime2", nullable: false, defaultValueSql: "SYSUTCDATETIME()"),
                    CompletedAt = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PlacementAttempts", x => x.Id);
                    table.CheckConstraint("CK_PlacementAttempts_Status", "[Status] IN ('InProgress', 'Completed', 'Abandoned')");
                    table.CheckConstraint("CK_PlacementAttempts_SuggestedLevel", "[SuggestedLevel] IS NULL OR [SuggestedLevel] BETWEEN 1 AND 5");
                    table.ForeignKey(
                        name: "FK_PlacementAttempts_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "PlacementQuestions",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    KanjiId = table.Column<int>(type: "int", nullable: true),
                    Content = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    JlptLevel = table.Column<int>(type: "int", nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false, defaultValue: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PlacementQuestions", x => x.Id);
                    table.CheckConstraint("CK_PlacementQuestions_JlptLevel", "[JlptLevel] BETWEEN 1 AND 5");
                    table.ForeignKey(
                        name: "FK_PlacementQuestions_Kanji_KanjiId",
                        column: x => x.KanjiId,
                        principalTable: "Kanji",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "PlacementOptions",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    QuestionId = table.Column<int>(type: "int", nullable: false),
                    OptionText = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    IsCorrect = table.Column<bool>(type: "bit", nullable: false, defaultValue: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PlacementOptions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PlacementOptions_PlacementQuestions_QuestionId",
                        column: x => x.QuestionId,
                        principalTable: "PlacementQuestions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "PlacementAttemptAnswers",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false, defaultValueSql: "NEWID()"),
                    AttemptId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    QuestionId = table.Column<int>(type: "int", nullable: false),
                    SelectedOptionId = table.Column<int>(type: "int", nullable: true),
                    IsCorrect = table.Column<bool>(type: "bit", nullable: false, defaultValue: false),
                    AnsweredAt = table.Column<DateTime>(type: "datetime2", nullable: false, defaultValueSql: "SYSUTCDATETIME()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PlacementAttemptAnswers", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PlacementAttemptAnswers_PlacementAttempts_AttemptId",
                        column: x => x.AttemptId,
                        principalTable: "PlacementAttempts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_PlacementAttemptAnswers_PlacementOptions_SelectedOptionId",
                        column: x => x.SelectedOptionId,
                        principalTable: "PlacementOptions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PlacementAttemptAnswers_PlacementQuestions_QuestionId",
                        column: x => x.QuestionId,
                        principalTable: "PlacementQuestions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.InsertData(
                table: "PlacementQuestions",
                columns: new[] { "Id", "Content", "IsActive", "JlptLevel", "KanjiId" },
                values: PlacementSeedData.GetQuestionInsertValues());

            migrationBuilder.InsertData(
                table: "PlacementOptions",
                columns: new[] { "Id", "IsCorrect", "OptionText", "QuestionId" },
                values: PlacementSeedData.GetOptionInsertValues());

            migrationBuilder.CreateIndex(
                name: "IX_PlacementAttemptAnswers_AttemptId_QuestionId",
                table: "PlacementAttemptAnswers",
                columns: new[] { "AttemptId", "QuestionId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PlacementAttemptAnswers_QuestionId",
                table: "PlacementAttemptAnswers",
                column: "QuestionId");

            migrationBuilder.CreateIndex(
                name: "IX_PlacementAttemptAnswers_SelectedOptionId",
                table: "PlacementAttemptAnswers",
                column: "SelectedOptionId");

            migrationBuilder.CreateIndex(
                name: "IX_PlacementAttempts_UserId_Status",
                table: "PlacementAttempts",
                columns: new[] { "UserId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_PlacementOptions_QuestionId",
                table: "PlacementOptions",
                column: "QuestionId");

            migrationBuilder.CreateIndex(
                name: "IX_PlacementQuestions_IsActive_JlptLevel",
                table: "PlacementQuestions",
                columns: new[] { "IsActive", "JlptLevel" });

            migrationBuilder.CreateIndex(
                name: "IX_PlacementQuestions_KanjiId",
                table: "PlacementQuestions",
                column: "KanjiId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PlacementAttemptAnswers");

            migrationBuilder.DropTable(
                name: "PlacementAttempts");

            migrationBuilder.DropTable(
                name: "PlacementOptions");

            migrationBuilder.DropTable(
                name: "PlacementQuestions");
        }
    }
}
