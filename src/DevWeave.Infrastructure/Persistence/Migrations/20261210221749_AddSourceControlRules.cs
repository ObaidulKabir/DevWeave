using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DevWeave.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// The rules a project sets for how agents use GitHub (ADR-003, phase 2), and on repository pointers which agent added them and
    /// whether somebody should look.
    /// </summary>
    public partial class AddSourceControlRules : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "AddedByAgent",
                table: "codebase_targets",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "NeedsLook",
                table: "codebase_targets",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateTable(
                name: "source_control_policies",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                    ProjectId = table.Column<Guid>(type: "uuid", nullable: false),
                    Version = table.Column<int>(type: "integer", nullable: false),
                    Modes = table.Column<string>(type: "jsonb", nullable: false),
                    ChangedBy = table.Column<Guid>(type: "uuid", nullable: false),
                    ChangedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_source_control_policies", x => x.Id);
                    table.ForeignKey(
                        name: "FK_source_control_policies_projects_ProjectId_TenantId",
                        columns: x => new { x.ProjectId, x.TenantId },
                        principalTable: "projects",
                        principalColumns: new[] { "Id", "TenantId" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_source_control_policies_ProjectId_TenantId",
                table: "source_control_policies",
                columns: new[] { "ProjectId", "TenantId" });

            migrationBuilder.CreateIndex(
                name: "IX_source_control_policies_TenantId_ProjectId_Version",
                table: "source_control_policies",
                columns: new[] { "TenantId", "ProjectId", "Version" },
                unique: true);

            // Versions are added and never changed, so that people can trust the history.
            migrationBuilder.Sql("""
                ALTER TABLE public.source_control_policies OWNER TO devweave_migrator;
                ALTER TABLE public.source_control_policies ENABLE ROW LEVEL SECURITY;
                CREATE POLICY source_control_policies_tenant_isolation ON public.source_control_policies FOR ALL TO devweave_app
                    USING ("TenantId" = NULLIF(current_setting('app.tenant_id', true), '')::uuid)
                    WITH CHECK ("TenantId" = NULLIF(current_setting('app.tenant_id', true), '')::uuid);
                REVOKE UPDATE, DELETE ON public.source_control_policies FROM devweave_app;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "source_control_policies");

            migrationBuilder.DropColumn(
                name: "AddedByAgent",
                table: "codebase_targets");

            migrationBuilder.DropColumn(
                name: "NeedsLook",
                table: "codebase_targets");
        }
    }
}
