using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Prepround.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class QuestionSuggestions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "QuestionSuggestions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    TopicId = table.Column<string>(type: "text", nullable: false),
                    LevelId = table.Column<string>(type: "text", nullable: false),
                    Language = table.Column<string>(type: "text", nullable: false),
                    Payload = table.Column<string>(type: "jsonb", nullable: false),
                    Status = table.Column<string>(type: "text", nullable: false),
                    Email = table.Column<string>(type: "text", nullable: true),
                    MailPending = table.Column<string>(type: "text", nullable: true),
                    RejectReason = table.Column<string>(type: "text", nullable: true),
                    ReviewNote = table.Column<string>(type: "text", nullable: true),
                    PublishedQuestionId = table.Column<string>(type: "text", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ReviewedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    PublishedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_QuestionSuggestions", x => x.Id);
                    table.CheckConstraint("CK_QuestionSuggestions_MailPending", "\"MailPending\" IS NULL OR \"MailPending\" IN ('pending', 'approved', 'rejected', 'published')");
                    table.CheckConstraint("CK_QuestionSuggestions_RejectReason", "\"RejectReason\" IS NULL OR \"RejectReason\" IN ('duplicate', 'incorrect', 'unclear', 'off-topic', 'other')");
                    table.CheckConstraint("CK_QuestionSuggestions_Status", "\"Status\" IN ('pending', 'approved', 'rejected', 'published')");
                    table.ForeignKey(
                        name: "FK_QuestionSuggestions_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_QuestionSuggestions_Status_CreatedAt",
                table: "QuestionSuggestions",
                columns: new[] { "Status", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_QuestionSuggestions_UserId_Status",
                table: "QuestionSuggestions",
                columns: new[] { "UserId", "Status" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "QuestionSuggestions");
        }
    }
}
