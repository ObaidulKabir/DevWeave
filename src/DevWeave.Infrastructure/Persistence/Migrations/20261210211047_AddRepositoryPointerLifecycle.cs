using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DevWeave.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// A repository pointer can be retired, and one of each repository is the primary one. The columns are on codebase_targets,
    /// whose tenant isolation policy from AddCoordinationPlaneTables covers them as it stands.
    /// </summary>
    public partial class AddRepositoryPointerLifecycle : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "IsPrimary",
                table: "codebase_targets",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "RetiredAt",
                table: "codebase_targets",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "RetiredBy",
                table: "codebase_targets",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "State",
                table: "codebase_targets",
                type: "integer",
                nullable: false,
                defaultValue: 1);

            // Pointers registered before this stay usable. The newest one of each repository becomes its primary one; GitHub does
            // not tell names apart by capitals.
            migrationBuilder.Sql("""
                UPDATE public.codebase_targets SET "IsPrimary" = true
                WHERE "Id" IN (
                    SELECT DISTINCT ON ("TenantId", "ProjectId", lower("Provider"), lower("RepositoryId")) "Id"
                    FROM public.codebase_targets
                    ORDER BY "TenantId", "ProjectId", lower("Provider"), lower("RepositoryId"), "CreatedAt" DESC, "Id");
                """);

            migrationBuilder.CreateIndex(
                name: "IX_codebase_targets_primary",
                table: "codebase_targets",
                columns: new[] { "TenantId", "ProjectId", "Provider", "RepositoryId" },
                unique: true,
                filter: "\"IsPrimary\"");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_codebase_targets_primary",
                table: "codebase_targets");

            migrationBuilder.DropColumn(
                name: "IsPrimary",
                table: "codebase_targets");

            migrationBuilder.DropColumn(
                name: "RetiredAt",
                table: "codebase_targets");

            migrationBuilder.DropColumn(
                name: "RetiredBy",
                table: "codebase_targets");

            migrationBuilder.DropColumn(
                name: "State",
                table: "codebase_targets");
        }
    }
}
