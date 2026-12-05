using DevWeave.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DevWeave.Infrastructure.Persistence.Migrations;

/// <summary>
/// Adds the optional owner-assigned alias on <c>principals</c>. Existing rows stay unnamed.
/// </summary>
[DbContext(typeof(DevWeaveDbContext))]
[Migration("20261205030000_AddAgentAlias")]
public sealed class AddAgentAlias : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "Alias",
            table: "principals",
            type: "character varying(100)",
            maxLength: 100,
            nullable: true);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "Alias",
            table: "principals");
    }
}
