using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DevWeave.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddMinorPlanVersions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "AsksToCheck",
                table: "plan_rebase_decisions",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<Guid>(
                name: "GoesOnUnder",
                table: "plan_rebase_decisions",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ReadAgainAt",
                table: "plan_rebase_decisions",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ReadAgainBy",
                table: "plan_rebase_decisions",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ReadAgainNote",
                table: "plan_rebase_decisions",
                type: "character varying(2000)",
                maxLength: 2000,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Major",
                table: "plan_baselines",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "Minor",
                table: "plan_baselines",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.CreateIndex(
                name: "IX_plan_rebase_decisions_TenantId_ProjectId",
                table: "plan_rebase_decisions",
                columns: new[] { "TenantId", "ProjectId" },
                filter: "\"GoesOnUnder\" IS NOT NULL");

            // Every version so far was a major one: version 3 is 3.0.
            migrationBuilder.Sql("""UPDATE public.plan_baselines SET "Major" = "ExpectedPlanVersion";""");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_plan_rebase_decisions_TenantId_ProjectId",
                table: "plan_rebase_decisions");

            migrationBuilder.DropColumn(
                name: "AsksToCheck",
                table: "plan_rebase_decisions");

            migrationBuilder.DropColumn(
                name: "GoesOnUnder",
                table: "plan_rebase_decisions");

            migrationBuilder.DropColumn(
                name: "ReadAgainAt",
                table: "plan_rebase_decisions");

            migrationBuilder.DropColumn(
                name: "ReadAgainBy",
                table: "plan_rebase_decisions");

            migrationBuilder.DropColumn(
                name: "ReadAgainNote",
                table: "plan_rebase_decisions");

            migrationBuilder.DropColumn(
                name: "Major",
                table: "plan_baselines");

            migrationBuilder.DropColumn(
                name: "Minor",
                table: "plan_baselines");
        }
    }
}
