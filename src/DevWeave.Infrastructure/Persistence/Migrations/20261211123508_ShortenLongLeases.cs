using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DevWeave.Infrastructure.Persistence.Migrations
{
    /// <summary>Leases have a limit now (TaskLease.MaxHold, 8 hours). One that was given for longer gets the same, counted from today. Its holder renews it as usual.</summary>
    public partial class ShortenLongLeases : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                UPDATE public.task_leases SET "ExpiresAt" = now() + interval '8 hours'
                WHERE "Status" = 'Active' AND "ExpiresAt" > now() + interval '8 hours';
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // How long they were before is not kept, and nothing needs it.
        }
    }
}
