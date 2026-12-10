using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DevWeave.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// What DevWeave needs to compare pushes with a project's rules (ADR-003, phase 2): a branch for each lease, when a lease ended,
    /// what GitHub may tell about pushes, where a change set comes from, and what was noticed.
    /// </summary>
    public partial class WatchPushes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Branch",
                table: "task_leases",
                type: "character varying(255)",
                maxLength: 255,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "EndedAt",
                table: "task_leases",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "ChangedPaths",
                table: "repository_connections",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "LastPushAt",
                table: "repository_connections",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Origin",
                table: "change_sets",
                type: "integer",
                nullable: false,
                // Agents reported every change set there is so far.
                defaultValue: 1);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "SeenOnGitHubAt",
                table: "change_sets",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "source_control_findings",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                    ProjectId = table.Column<Guid>(type: "uuid", nullable: false),
                    ConnectionId = table.Column<Guid>(type: "uuid", nullable: false),
                    Control = table.Column<int>(type: "integer", nullable: false),
                    Mode = table.Column<int>(type: "integer", nullable: false),
                    Outcome = table.Column<int>(type: "integer", nullable: false),
                    Branch = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    CommitSha = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    WorkPackageId = table.Column<Guid>(type: "uuid", nullable: true),
                    LeaseId = table.Column<Guid>(type: "uuid", nullable: true),
                    AgentId = table.Column<Guid>(type: "uuid", nullable: true),
                    Says = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    SeenAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_source_control_findings", x => x.Id);
                    table.ForeignKey(
                        name: "FK_source_control_findings_repository_connections_ConnectionId~",
                        columns: x => new { x.ConnectionId, x.TenantId, x.ProjectId },
                        principalTable: "repository_connections",
                        principalColumns: new[] { "Id", "TenantId", "ProjectId" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_task_leases_TenantId_ProjectId_Branch",
                table: "task_leases",
                columns: new[] { "TenantId", "ProjectId", "Branch" });

            migrationBuilder.CreateIndex(
                name: "IX_source_control_findings_ConnectionId_Control_Branch_CommitS~",
                table: "source_control_findings",
                columns: new[] { "ConnectionId", "Control", "Branch", "CommitSha" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_source_control_findings_ConnectionId_TenantId_ProjectId",
                table: "source_control_findings",
                columns: new[] { "ConnectionId", "TenantId", "ProjectId" });

            migrationBuilder.CreateIndex(
                name: "IX_source_control_findings_TenantId_ProjectId_SeenAt",
                table: "source_control_findings",
                columns: new[] { "TenantId", "ProjectId", "SeenAt" });

            migrationBuilder.Sql("""
                ALTER TABLE public.source_control_findings OWNER TO devweave_migrator;
                ALTER TABLE public.source_control_findings ENABLE ROW LEVEL SECURITY;
                CREATE POLICY source_control_findings_tenant_isolation ON public.source_control_findings FOR ALL TO devweave_app
                    USING ("TenantId" = NULLIF(current_setting('app.tenant_id', true), '')::uuid)
                    WITH CHECK ("TenantId" = NULLIF(current_setting('app.tenant_id', true), '')::uuid);
                """);

            // The registry says what each connected repository may tell. Pushes are new in it; names of files stay off until somebody
            // allows them.
            migrationBuilder.Sql("""
                UPDATE public.integrations i
                SET "AllowedMetadataFields" = i."AllowedMetadataFields" ||
                    ARRAY['push.ref', 'push.after', 'push.commits.id', 'push.commits.distinct', 'repository.pushed_at']::text[]
                FROM public.repository_connections c
                WHERE c."IntegrationId" = i."Id" AND NOT i."AllowedMetadataFields" @> ARRAY['push.ref']::text[];
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "source_control_findings");

            migrationBuilder.DropIndex(
                name: "IX_task_leases_TenantId_ProjectId_Branch",
                table: "task_leases");

            migrationBuilder.DropColumn(
                name: "Branch",
                table: "task_leases");

            migrationBuilder.DropColumn(
                name: "EndedAt",
                table: "task_leases");

            migrationBuilder.DropColumn(
                name: "ChangedPaths",
                table: "repository_connections");

            migrationBuilder.DropColumn(
                name: "LastPushAt",
                table: "repository_connections");

            migrationBuilder.DropColumn(
                name: "Origin",
                table: "change_sets");

            migrationBuilder.DropColumn(
                name: "SeenOnGitHubAt",
                table: "change_sets");
        }
    }
}
