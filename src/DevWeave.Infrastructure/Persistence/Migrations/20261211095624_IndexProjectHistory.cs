using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DevWeave.Infrastructure.Persistence.Migrations
{
    /// <summary>The history of a project is read from the audit log, where a record names its project in the metadata. EF cannot model this index.</summary>
    public partial class IndexProjectHistory : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                CREATE INDEX "IX_audit_logs_project" ON public.audit_logs ("TenantId", ("MetadataJson" ->> 'projectId'), "OccurredAt" DESC);
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""DROP INDEX IF EXISTS public."IX_audit_logs_project";""");
        }
    }
}
