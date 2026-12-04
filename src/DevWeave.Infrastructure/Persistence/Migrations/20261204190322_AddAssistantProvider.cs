using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DevWeave.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddAssistantProvider : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "FailedOverFrom",
                table: "assistant_usage",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Provider",
                table: "assistant_usage",
                type: "character varying(50)",
                maxLength: 50,
                nullable: false,
                defaultValue: "anthropic");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "FailedOverFrom",
                table: "assistant_usage");

            migrationBuilder.DropColumn(
                name: "Provider",
                table: "assistant_usage");
        }
    }
}
