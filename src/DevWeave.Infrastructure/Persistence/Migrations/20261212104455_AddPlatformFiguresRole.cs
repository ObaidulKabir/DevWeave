using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DevWeave.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// The only way to read across tenants (ADR-006): a role that may read the columns the platform figures are made of, and
    /// nothing else. It may not write, and it may not read a title, a text, a person or a key. A new figure needs a new grant here.
    /// </summary>
    public partial class AddPlatformFiguresRole : Migration
    {
        // Names, states and times. Nothing a tenant wrote, except the names of the tenant and its projects.
        private static readonly (string Table, string Columns, bool Isolated)[] Readable =
        [
            ("tenants", "\"Id\", \"Name\", \"CreatedAt\"", false),
            ("memberships", "\"TenantId\", \"Status\"", true),
            ("projects", "\"Id\", \"TenantId\", \"Name\", \"Status\", \"CreatedAt\", \"IsDeleted\"", true),
            ("plan_baselines", "\"TenantId\", \"ProjectId\", \"CreatedAt\"", true),
            ("work_items", "\"Id\", \"TenantId\", \"ProjectId\", \"PlannedState\", \"ReportedState\", \"ApprovalState\", \"UpdatedAt\"", true),
            ("work_item_transitions", "\"TenantId\", \"ProjectId\", \"WorkItemId\", \"Dimension\", \"ToState\", \"RecordedAt\"", true),
            ("knowledge_items", "\"TenantId\", \"ProjectId\", \"State\", \"CreatedAt\"", true),
            ("agent_runtime_instances", "\"TenantId\", \"ProjectId\", \"LastHeartbeatAt\"", true),
        ];

        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Roles belong to the whole database server, and several databases can be migrated at once.
            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    PERFORM pg_advisory_xact_lock(hashtext('devweave.roles'));
                    IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'devweave_platform') THEN
                        BEGIN
                            CREATE ROLE devweave_platform NOLOGIN;
                        EXCEPTION
                            WHEN unique_violation OR duplicate_object THEN
                                NULL;
                        END;
                    END IF;
                END $$;
                """);

            migrationBuilder.Sql("GRANT USAGE ON SCHEMA public TO devweave_platform;");
            foreach (var (table, columns, isolated) in Readable)
            {
                migrationBuilder.Sql($"GRANT SELECT ({columns}) ON public.{table} TO devweave_platform;");
                if (isolated)
                {
                    migrationBuilder.Sql($"DROP POLICY IF EXISTS {table}_platform_figures ON public.{table};");
                    migrationBuilder.Sql($"CREATE POLICY {table}_platform_figures ON public.{table} FOR SELECT TO devweave_platform USING (true);");
                }
            }
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // The role may serve other databases on the same server, so it stays; what it may read here goes.
            foreach (var (table, columns, isolated) in Readable)
            {
                if (isolated)
                    migrationBuilder.Sql($"DROP POLICY IF EXISTS {table}_platform_figures ON public.{table};");
                migrationBuilder.Sql($"REVOKE SELECT ({columns}) ON public.{table} FROM devweave_platform;");
            }
        }
    }
}
