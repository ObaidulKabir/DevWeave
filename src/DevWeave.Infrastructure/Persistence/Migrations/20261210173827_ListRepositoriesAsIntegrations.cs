using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DevWeave.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Every GitHub connection becomes an entry in the integration registry, and says whether pull request titles may be kept.
    /// Both columns are on repository_connections, whose tenant isolation policy covers them as it stands. integrations keeps its
    /// own policy from SecurityHardeningV2.
    /// </summary>
    public partial class ListRepositoriesAsIntegrations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "IntegrationId",
                table: "repository_connections",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "PullRequestTitles",
                table: "repository_connections",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateIndex(
                name: "IX_repository_connections_IntegrationId",
                table: "repository_connections",
                column: "IntegrationId",
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_repository_connections_integrations_IntegrationId",
                table: "repository_connections",
                column: "IntegrationId",
                principalTable: "integrations",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            // Repositories connected before this have an entry too. Titles stay off for them, as for new ones.
            migrationBuilder.Sql("""
                INSERT INTO public.integrations ("Id", "TenantId", "Provider", "Scope", "CredentialRef", "Status", "AllowedMetadataFields", "CreatedAt", "UpdatedAt")
                SELECT gen_random_uuid(), c."TenantId", 'github', left('project:' || c."ProjectId" || '/repo:' || c."Repository", 200),
                       'repository-connection:' || c."Id", CASE WHEN c."ProtectedSecret" IS NULL THEN 2 ELSE 1 END,
                       ARRAY['pull_request.number', 'pull_request.state', 'pull_request.head.ref', 'pull_request.head.sha', 'pull_request.updated_at',
                             'check_run.name', 'check_run.status', 'check_run.conclusion', 'check_run.html_url',
                             'status.context', 'status.state', 'status.target_url']::text[],
                       c."ConnectedAt", now()
                FROM public.repository_connections c
                WHERE c."IntegrationId" IS NULL;

                UPDATE public.repository_connections c SET "IntegrationId" = i."Id"
                FROM public.integrations i
                WHERE c."IntegrationId" IS NULL AND i."Provider" = 'github' AND i."TenantId" = c."TenantId"
                  AND i."CredentialRef" = 'repository-connection:' || c."Id";
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // The registry entries stay: they say which repositories were connected, and they hold no secret.
            migrationBuilder.DropForeignKey(
                name: "FK_repository_connections_integrations_IntegrationId",
                table: "repository_connections");

            migrationBuilder.DropIndex(
                name: "IX_repository_connections_IntegrationId",
                table: "repository_connections");

            migrationBuilder.DropColumn(
                name: "IntegrationId",
                table: "repository_connections");

            migrationBuilder.DropColumn(
                name: "PullRequestTitles",
                table: "repository_connections");
        }
    }
}
