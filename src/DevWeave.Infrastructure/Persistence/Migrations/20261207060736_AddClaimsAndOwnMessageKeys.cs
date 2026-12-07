using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DevWeave.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddClaimsAndOwnMessageKeys : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_integration_queue_items_TenantId_IdempotencyKey",
                table: "integration_queue_items");

            migrationBuilder.DropIndex(
                name: "IX_coordination_messages_TenantId_IdempotencyKey",
                table: "coordination_messages");

            migrationBuilder.AddColumn<Guid>(
                name: "ClaimId",
                table: "work_items",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "GiveBackCount",
                table: "work_items",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<Guid[]>(
                name: "GoesOnWithout",
                table: "work_items",
                type: "uuid[]",
                nullable: false,
                defaultValueSql: "'{}'::uuid[]");

            migrationBuilder.CreateIndex(
                name: "IX_integration_queue_items_TenantId_ChangeSetId_IdempotencyKey",
                table: "integration_queue_items",
                columns: new[] { "TenantId", "ChangeSetId", "IdempotencyKey" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_coordination_messages_ChannelId_SenderId_IdempotencyKey",
                table: "coordination_messages",
                columns: new[] { "ChannelId", "SenderId", "IdempotencyKey" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_integration_queue_items_TenantId_ChangeSetId_IdempotencyKey",
                table: "integration_queue_items");

            migrationBuilder.DropIndex(
                name: "IX_coordination_messages_ChannelId_SenderId_IdempotencyKey",
                table: "coordination_messages");

            migrationBuilder.DropColumn(
                name: "ClaimId",
                table: "work_items");

            migrationBuilder.DropColumn(
                name: "GiveBackCount",
                table: "work_items");

            migrationBuilder.DropColumn(
                name: "GoesOnWithout",
                table: "work_items");

            migrationBuilder.CreateIndex(
                name: "IX_integration_queue_items_TenantId_IdempotencyKey",
                table: "integration_queue_items",
                columns: new[] { "TenantId", "IdempotencyKey" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_coordination_messages_TenantId_IdempotencyKey",
                table: "coordination_messages",
                columns: new[] { "TenantId", "IdempotencyKey" },
                unique: true);
        }
    }
}
