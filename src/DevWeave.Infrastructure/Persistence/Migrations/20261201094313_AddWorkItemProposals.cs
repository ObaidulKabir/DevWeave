using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DevWeave.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddWorkItemProposals : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "work_item_proposals",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                    ProjectId = table.Column<Guid>(type: "uuid", nullable: false),
                    KnowledgeItemId = table.Column<Guid>(type: "uuid", nullable: false),
                    RevisionId = table.Column<Guid>(type: "uuid", nullable: false),
                    Key = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Description = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: false),
                    DependsOnWorkItemIds = table.Column<List<Guid>>(type: "uuid[]", nullable: false),
                    ProposedBy = table.Column<Guid>(type: "uuid", nullable: false),
                    ProposedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    ResolvedWorkItemId = table.Column<Guid>(type: "uuid", nullable: true),
                    ReviewedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    ReviewedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    DecisionNote = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_work_item_proposals", x => x.Id);
                    table.ForeignKey(
                        name: "FK_work_item_proposals_knowledge_items_KnowledgeItemId_TenantI~",
                        columns: x => new { x.KnowledgeItemId, x.TenantId, x.ProjectId },
                        principalTable: "knowledge_items",
                        principalColumns: new[] { "Id", "TenantId", "ProjectId" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_work_item_proposals_KnowledgeItemId_TenantId_ProjectId",
                table: "work_item_proposals",
                columns: new[] { "KnowledgeItemId", "TenantId", "ProjectId" });

            migrationBuilder.CreateIndex(
                name: "IX_work_item_proposals_TenantId_ProjectId_Status",
                table: "work_item_proposals",
                columns: new[] { "TenantId", "ProjectId", "Status" });

            migrationBuilder.Sql("""
                ALTER TABLE public.work_item_proposals OWNER TO devweave_migrator;
                ALTER TABLE public.work_item_proposals ENABLE ROW LEVEL SECURITY;
                CREATE POLICY work_item_proposals_tenant_isolation ON public.work_item_proposals FOR ALL TO devweave_app
                    USING ("TenantId" = NULLIF(current_setting('app.tenant_id', true), '')::uuid)
                    WITH CHECK ("TenantId" = NULLIF(current_setting('app.tenant_id', true), '')::uuid);
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "work_item_proposals");
        }
    }
}
