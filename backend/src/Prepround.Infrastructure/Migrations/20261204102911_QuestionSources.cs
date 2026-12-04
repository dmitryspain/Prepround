using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Prepround.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class QuestionSources : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Sources",
                table: "Questions",
                type: "jsonb",
                nullable: false,
                defaultValueSql: "'[]'::jsonb");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Sources",
                table: "Questions");
        }
    }
}
