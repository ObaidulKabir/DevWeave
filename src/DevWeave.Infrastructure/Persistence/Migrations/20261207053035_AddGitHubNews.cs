using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DevWeave.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddGitHubNews : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "repository_connections",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                    ProjectId = table.Column<Guid>(type: "uuid", nullable: false),
                    Repository = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    ProtectedSecret = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    ConnectedBy = table.Column<Guid>(type: "uuid", nullable: false),
                    ConnectedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    LastHeardAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_repository_connections", x => x.Id);
                    table.UniqueConstraint("AK_repository_connections_Id_TenantId_ProjectId", x => new { x.Id, x.TenantId, x.ProjectId });
                    table.ForeignKey(
                        name: "FK_repository_connections_projects_ProjectId_TenantId",
                        columns: x => new { x.ProjectId, x.TenantId },
                        principalTable: "projects",
                        principalColumns: new[] { "Id", "TenantId" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "commit_checks",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                    ProjectId = table.Column<Guid>(type: "uuid", nullable: false),
                    ConnectionId = table.Column<Guid>(type: "uuid", nullable: false),
                    Sha = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Suite = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    Name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Run = table.Column<long>(type: "bigint", nullable: false),
                    Result = table.Column<int>(type: "integer", nullable: false),
                    Url = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    HeardAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_commit_checks", x => x.Id);
                    table.ForeignKey(
                        name: "FK_commit_checks_repository_connections_ConnectionId_TenantId_~",
                        columns: x => new { x.ConnectionId, x.TenantId, x.ProjectId },
                        principalTable: "repository_connections",
                        principalColumns: new[] { "Id", "TenantId", "ProjectId" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "pull_requests",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                    ProjectId = table.Column<Guid>(type: "uuid", nullable: false),
                    ConnectionId = table.Column<Guid>(type: "uuid", nullable: false),
                    Number = table.Column<int>(type: "integer", nullable: false),
                    Title = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    Branch = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    HeadSha = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    State = table.Column<int>(type: "integer", nullable: false),
                    WorkItemIds = table.Column<Guid[]>(type: "uuid[]", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_pull_requests", x => x.Id);
                    table.ForeignKey(
                        name: "FK_pull_requests_repository_connections_ConnectionId_TenantId_~",
                        columns: x => new { x.ConnectionId, x.TenantId, x.ProjectId },
                        principalTable: "repository_connections",
                        principalColumns: new[] { "Id", "TenantId", "ProjectId" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_commit_checks_ConnectionId_Sha_Suite_Name",
                table: "commit_checks",
                columns: new[] { "ConnectionId", "Sha", "Suite", "Name" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_commit_checks_ConnectionId_TenantId_ProjectId",
                table: "commit_checks",
                columns: new[] { "ConnectionId", "TenantId", "ProjectId" });

            migrationBuilder.CreateIndex(
                name: "IX_commit_checks_TenantId_ProjectId_Sha",
                table: "commit_checks",
                columns: new[] { "TenantId", "ProjectId", "Sha" });

            migrationBuilder.CreateIndex(
                name: "IX_pull_requests_ConnectionId_Number",
                table: "pull_requests",
                columns: new[] { "ConnectionId", "Number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_pull_requests_ConnectionId_TenantId_ProjectId",
                table: "pull_requests",
                columns: new[] { "ConnectionId", "TenantId", "ProjectId" });

            migrationBuilder.CreateIndex(
                name: "IX_pull_requests_TenantId_ProjectId",
                table: "pull_requests",
                columns: new[] { "TenantId", "ProjectId" });

            migrationBuilder.CreateIndex(
                name: "IX_repository_connections_ProjectId_TenantId",
                table: "repository_connections",
                columns: new[] { "ProjectId", "TenantId" });

            migrationBuilder.CreateIndex(
                name: "IX_repository_connections_TenantId_ProjectId_Repository",
                table: "repository_connections",
                columns: new[] { "TenantId", "ProjectId", "Repository" },
                unique: true);

            migrationBuilder.Sql("""
                ALTER TABLE public.repository_connections OWNER TO devweave_migrator;
                ALTER TABLE public.repository_connections ENABLE ROW LEVEL SECURITY;
                CREATE POLICY repository_connections_tenant_isolation ON public.repository_connections FOR ALL TO devweave_app
                    USING ("TenantId" = NULLIF(current_setting('app.tenant_id', true), '')::uuid)
                    WITH CHECK ("TenantId" = NULLIF(current_setting('app.tenant_id', true), '')::uuid);
                """);

            migrationBuilder.Sql("""
                ALTER TABLE public.pull_requests OWNER TO devweave_migrator;
                ALTER TABLE public.pull_requests ENABLE ROW LEVEL SECURITY;
                CREATE POLICY pull_requests_tenant_isolation ON public.pull_requests FOR ALL TO devweave_app
                    USING ("TenantId" = NULLIF(current_setting('app.tenant_id', true), '')::uuid)
                    WITH CHECK ("TenantId" = NULLIF(current_setting('app.tenant_id', true), '')::uuid);
                """);

            migrationBuilder.Sql("""
                ALTER TABLE public.commit_checks OWNER TO devweave_migrator;
                ALTER TABLE public.commit_checks ENABLE ROW LEVEL SECURITY;
                CREATE POLICY commit_checks_tenant_isolation ON public.commit_checks FOR ALL TO devweave_app
                    USING ("TenantId" = NULLIF(current_setting('app.tenant_id', true), '')::uuid)
                    WITH CHECK ("TenantId" = NULLIF(current_setting('app.tenant_id', true), '')::uuid);
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "commit_checks");

            migrationBuilder.DropTable(
                name: "pull_requests");

            migrationBuilder.DropTable(
                name: "repository_connections");
        }
    }
}
