using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Prepround.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class TheoryArticles : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "TheoryArticles",
                columns: table => new
                {
                    Id = table.Column<string>(type: "text", nullable: false),
                    FieldId = table.Column<string>(type: "text", nullable: false),
                    TopicId = table.Column<string>(type: "text", nullable: false),
                    Order = table.Column<int>(type: "integer", nullable: false),
                    Sources = table.Column<string>(type: "jsonb", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TheoryArticles", x => x.Id);
                    table.ForeignKey(
                        name: "FK_TheoryArticles_Topics_FieldId_TopicId",
                        columns: x => new { x.FieldId, x.TopicId },
                        principalTable: "Topics",
                        principalColumns: new[] { "FieldId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "TheoryArticleContents",
                columns: table => new
                {
                    ArticleId = table.Column<string>(type: "text", nullable: false),
                    Language = table.Column<string>(type: "text", nullable: false),
                    Title = table.Column<string>(type: "text", nullable: false),
                    Summary = table.Column<string>(type: "text", nullable: false),
                    Sections = table.Column<string>(type: "jsonb", nullable: false),
                    ReadingMinutes = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TheoryArticleContents", x => new { x.ArticleId, x.Language });
                    table.ForeignKey(
                        name: "FK_TheoryArticleContents_TheoryArticles_ArticleId",
                        column: x => x.ArticleId,
                        principalTable: "TheoryArticles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_TheoryArticles_FieldId_TopicId",
                table: "TheoryArticles",
                columns: new[] { "FieldId", "TopicId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "TheoryArticleContents");

            migrationBuilder.DropTable(
                name: "TheoryArticles");
        }
    }
}
