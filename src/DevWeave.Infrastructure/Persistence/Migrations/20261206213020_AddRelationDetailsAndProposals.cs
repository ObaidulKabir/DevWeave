using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DevWeave.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddRelationDetailsAndProposals : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Details",
                table: "relationships",
                type: "jsonb",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "relation_proposals",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                    ProjectId = table.Column<Guid>(type: "uuid", nullable: false),
                    SourceItemId = table.Column<Guid>(type: "uuid", nullable: false),
                    TargetItemId = table.Column<Guid>(type: "uuid", nullable: false),
                    RelationTypeCode = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Rationale = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    Details = table.Column<string>(type: "jsonb", nullable: true),
                    ReplacesRelationshipId = table.Column<Guid>(type: "uuid", nullable: true),
                    ProposedBy = table.Column<Guid>(type: "uuid", nullable: false),
                    ProposedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    ResolvedRelationshipId = table.Column<Guid>(type: "uuid", nullable: true),
                    ReviewedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    ReviewedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    DecisionNote = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_relation_proposals", x => x.Id);
                    table.ForeignKey(
                        name: "FK_relation_proposals_knowledge_items_SourceItemId_TenantId_Pr~",
                        columns: x => new { x.SourceItemId, x.TenantId, x.ProjectId },
                        principalTable: "knowledge_items",
                        principalColumns: new[] { "Id", "TenantId", "ProjectId" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_relation_proposals_knowledge_items_TargetItemId_TenantId_Pr~",
                        columns: x => new { x.TargetItemId, x.TenantId, x.ProjectId },
                        principalTable: "knowledge_items",
                        principalColumns: new[] { "Id", "TenantId", "ProjectId" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_relation_proposals_SourceItemId_TenantId_ProjectId",
                table: "relation_proposals",
                columns: new[] { "SourceItemId", "TenantId", "ProjectId" });

            migrationBuilder.CreateIndex(
                name: "IX_relation_proposals_TargetItemId_TenantId_ProjectId",
                table: "relation_proposals",
                columns: new[] { "TargetItemId", "TenantId", "ProjectId" });

            migrationBuilder.CreateIndex(
                name: "IX_relation_proposals_TenantId_ProjectId_Status",
                table: "relation_proposals",
                columns: new[] { "TenantId", "ProjectId", "Status" });

            migrationBuilder.Sql("""
                ALTER TABLE public.relation_proposals OWNER TO devweave_migrator;
                ALTER TABLE public.relation_proposals ENABLE ROW LEVEL SECURITY;
                CREATE POLICY relation_proposals_tenant_isolation ON public.relation_proposals FOR ALL TO devweave_app
                    USING ("TenantId" = NULLIF(current_setting('app.tenant_id', true), '')::uuid)
                    WITH CHECK ("TenantId" = NULLIF(current_setting('app.tenant_id', true), '')::uuid);
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "relation_proposals");

            migrationBuilder.DropColumn(
                name: "Details",
                table: "relationships");
        }
    }
}
