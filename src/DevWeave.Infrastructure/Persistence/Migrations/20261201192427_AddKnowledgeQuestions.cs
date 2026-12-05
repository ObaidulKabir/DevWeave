using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DevWeave.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddKnowledgeQuestions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "knowledge_questions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                    ProjectId = table.Column<Guid>(type: "uuid", nullable: false),
                    KnowledgeItemId = table.Column<Guid>(type: "uuid", nullable: false),
                    RevisionId = table.Column<Guid>(type: "uuid", nullable: false),
                    Field = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    Text = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    AskedBy = table.Column<Guid>(type: "uuid", nullable: false),
                    AskedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    Answer = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true),
                    AnsweredBy = table.Column<Guid>(type: "uuid", nullable: true),
                    AnsweredAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_knowledge_questions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_knowledge_questions_knowledge_items_KnowledgeItemId_TenantI~",
                        columns: x => new { x.KnowledgeItemId, x.TenantId, x.ProjectId },
                        principalTable: "knowledge_items",
                        principalColumns: new[] { "Id", "TenantId", "ProjectId" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_knowledge_questions_KnowledgeItemId_TenantId_ProjectId",
                table: "knowledge_questions",
                columns: new[] { "KnowledgeItemId", "TenantId", "ProjectId" });

            migrationBuilder.CreateIndex(
                name: "IX_knowledge_questions_TenantId_ProjectId_Status",
                table: "knowledge_questions",
                columns: new[] { "TenantId", "ProjectId", "Status" });

            migrationBuilder.Sql("""
                ALTER TABLE public.knowledge_questions OWNER TO devweave_migrator;
                ALTER TABLE public.knowledge_questions ENABLE ROW LEVEL SECURITY;
                CREATE POLICY knowledge_questions_tenant_isolation ON public.knowledge_questions FOR ALL TO devweave_app
                    USING ("TenantId" = NULLIF(current_setting('app.tenant_id', true), '')::uuid)
                    WITH CHECK ("TenantId" = NULLIF(current_setting('app.tenant_id', true), '')::uuid);
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "knowledge_questions");
        }
    }
}
