using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace DevWeave.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Adds the design catalogue's 24 relations, and lets a rule say "within one family". Rules that changed apply to new
    /// relationships only; existing ones are not touched. A relation an installation registered itself under the same code
    /// is kept.
    /// </summary>
    public partial class AddDesignRelations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "WithinFamily",
                table: "relation_types",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.UpdateData(
                table: "relation_types",
                keyColumn: "Id",
                keyValue: new Guid("00000000-0000-0000-0000-000000000001"),
                column: "WithinFamily",
                value: true);

            migrationBuilder.UpdateData(
                table: "relation_types",
                keyColumn: "Id",
                keyValue: new Guid("00000000-0000-0000-0000-000000000002"),
                column: "WithinFamily",
                value: false);

            migrationBuilder.UpdateData(
                table: "relation_types",
                keyColumn: "Id",
                keyValue: new Guid("00000000-0000-0000-0000-000000000003"),
                columns: new[] { "AllowedSourceTypeIds", "AllowedTargetTypeIds", "WithinFamily" },
                values: new object[] { new[] { "architecture.component", "design.component", "plan.component", "plan.module", "architecture.interface", "architecture.data-store", "architecture.decision", "design.decision", "plan.decision", "specification.technical", "plan.specification", "experience.screen", "behaviour.flow", "behaviour.state-machine", "plan.design", "plan.architecture" }, new[] { "requirements.functional", "plan.requirement", "requirements.nonfunctional", "requirements.constraint", "plan.constraint", "plan.acceptance", "plan.criterion", "domain.business-rule" }, false });

            migrationBuilder.UpdateData(
                table: "relation_types",
                keyColumn: "Id",
                keyValue: new Guid("00000000-0000-0000-0000-000000000004"),
                columns: new[] { "AllowedSourceTypeIds", "AllowedTargetTypeIds", "WithinFamily" },
                values: new object[] { new[] { "architecture.component", "design.component", "plan.component", "plan.module", "plan.implementation" }, new[] { "architecture.interface", "specification.technical", "plan.specification", "behaviour.state-machine", "plan.requirement", "plan.constraint" }, false });

            migrationBuilder.UpdateData(
                table: "relation_types",
                keyColumn: "Id",
                keyValue: new Guid("00000000-0000-0000-0000-000000000005"),
                columns: new[] { "AllowedSourceTypeIds", "AllowedTargetTypeIds", "WithinFamily" },
                values: new object[] { new[] { "experience.feedback", "learning.lesson", "plan.test", "plan.test-case", "plan.verification", "plan.evidence" }, new[] { "strategy.goal", "plan.goal", "strategy.assumption", "strategy.persona", "requirements.functional", "plan.requirement", "requirements.nonfunctional", "requirements.constraint", "plan.constraint", "plan.acceptance", "plan.criterion" }, false });

            migrationBuilder.UpdateData(
                table: "relation_types",
                keyColumn: "Id",
                keyValue: new Guid("00000000-0000-0000-0000-000000000006"),
                column: "WithinFamily",
                value: false);

            migrationBuilder.UpdateData(
                table: "relation_types",
                keyColumn: "Id",
                keyValue: new Guid("00000000-0000-0000-0000-000000000007"),
                column: "WithinFamily",
                value: false);

            migrationBuilder.UpdateData(
                table: "relation_types",
                keyColumn: "Id",
                keyValue: new Guid("00000000-0000-0000-0000-000000000008"),
                column: "WithinFamily",
                value: false);

            migrationBuilder.UpdateData(
                table: "relation_types",
                keyColumn: "Id",
                keyValue: new Guid("00000000-0000-0000-0000-000000000009"),
                column: "WithinFamily",
                value: false);

            migrationBuilder.UpdateData(
                table: "relation_types",
                keyColumn: "Id",
                keyValue: new Guid("00000000-0000-0000-0000-00000000000a"),
                column: "WithinFamily",
                value: false);

            migrationBuilder.UpdateData(
                table: "relation_types",
                keyColumn: "Id",
                keyValue: new Guid("00000000-0000-0000-0000-00000000000b"),
                columns: new[] { "Direction", "WithinFamily" },
                values: new object[] { 2, false });

            migrationBuilder.InsertUnlessRegistered(
                "relation_types",
                new[] { "Id", "AllowedSourceTypeIds", "AllowedTargetTypeIds", "Cardinality", "Code", "Direction", "Name", "Status", "WithinFamily" },
                new object[,]
                {
                    { new Guid("00000000-0000-0000-0000-00000000000c"), new[] { "strategy.goal", "plan.goal", "requirements.functional", "plan.requirement", "requirements.nonfunctional", "requirements.constraint", "plan.constraint", "plan.acceptance", "plan.criterion", "experience.screen", "behaviour.flow", "architecture.component", "design.component", "plan.component", "plan.module", "architecture.decision", "design.decision", "plan.decision" }, new[] { "strategy.goal", "plan.goal", "strategy.vision" }, 1, "contributes_to", 1, "Contributes To", 1, false },
                    { new Guid("00000000-0000-0000-0000-00000000000d"), new[] { "strategy.goal", "plan.goal", "requirements.functional", "plan.requirement", "requirements.nonfunctional", "requirements.constraint", "plan.constraint", "plan.acceptance", "plan.criterion", "experience.screen", "behaviour.flow" }, new[] { "strategy.persona" }, 1, "serves", 1, "Serves", 1, false },
                    { new Guid("00000000-0000-0000-0000-00000000000e"), new string[0], new string[0], 1, "refines", 1, "Refines", 1, true },
                    { new Guid("00000000-0000-0000-0000-00000000000f"), new string[0], new[] { "strategy.assumption" }, 1, "based_on", 1, "Based On", 1, false },
                    { new Guid("00000000-0000-0000-0000-000000000010"), new[] { "domain.entity" }, new[] { "domain.entity" }, 1, "associates_with", 2, "Associates With", 1, false },
                    { new Guid("00000000-0000-0000-0000-000000000011"), new[] { "domain.event", "strategy.persona", "architecture.external-system", "experience.screen", "behaviour.flow" }, new[] { "behaviour.flow", "behaviour.state-machine" }, 1, "triggers", 1, "Triggers", 1, false },
                    { new Guid("00000000-0000-0000-0000-000000000012"), new[] { "strategy.persona", "architecture.component", "design.component", "plan.component", "plan.module", "architecture.external-system", "security.role" }, new[] { "behaviour.flow" }, 1, "participates_in", 1, "Participates In", 1, false },
                    { new Guid("00000000-0000-0000-0000-000000000013"), new[] { "architecture.component", "design.component", "plan.component", "plan.module", "behaviour.flow", "architecture.external-system" }, new[] { "domain.event" }, 1, "emits", 1, "Emits", 1, false },
                    { new Guid("00000000-0000-0000-0000-000000000014"), new[] { "architecture.component", "design.component", "plan.component", "plan.module", "behaviour.flow", "domain.business-rule" }, new[] { "domain.event" }, 1, "reacts_to", 1, "Reacts To", 1, false },
                    { new Guid("00000000-0000-0000-0000-000000000015"), new[] { "architecture.component", "design.component", "plan.component", "plan.module", "behaviour.flow", "experience.screen" }, new[] { "domain.entity", "architecture.data-store" }, 1, "reads", 1, "Reads", 1, false },
                    { new Guid("00000000-0000-0000-0000-000000000016"), new[] { "architecture.component", "design.component", "plan.component", "plan.module", "behaviour.flow", "experience.screen" }, new[] { "domain.entity", "architecture.data-store" }, 1, "writes", 1, "Writes", 1, false },
                    { new Guid("00000000-0000-0000-0000-000000000017"), new[] { "architecture.data-store" }, new[] { "domain.entity" }, 1, "stores", 1, "Stores", 1, false },
                    { new Guid("00000000-0000-0000-0000-000000000018"), new[] { "architecture.data-store", "architecture.component", "design.component", "plan.component", "plan.module", "architecture.external-system" }, new[] { "architecture.data-store", "architecture.component", "design.component", "plan.component", "plan.module", "architecture.external-system" }, 1, "flows_to", 1, "Flows To", 1, false },
                    { new Guid("00000000-0000-0000-0000-000000000019"), new[] { "architecture.component", "design.component", "plan.component", "plan.module", "architecture.external-system" }, new[] { "architecture.interface" }, 1, "exposes", 1, "Exposes", 1, false },
                    { new Guid("00000000-0000-0000-0000-00000000001a"), new[] { "architecture.component", "design.component", "plan.component", "plan.module" }, new[] { "architecture.component", "design.component", "plan.component", "plan.module", "architecture.interface", "architecture.external-system", "architecture.data-store" }, 1, "uses", 1, "Uses", 1, false },
                    { new Guid("00000000-0000-0000-0000-00000000001b"), new[] { "architecture.component", "design.component", "plan.component", "plan.module", "architecture.data-store" }, new[] { "architecture.node", "delivery.environment" }, 1, "runs_on", 1, "Runs On", 1, false },
                    { new Guid("00000000-0000-0000-0000-00000000001c"), new[] { "architecture.decision", "design.decision", "plan.decision", "requirements.constraint", "plan.constraint", "requirements.nonfunctional", "specification.technical", "plan.specification", "domain.business-rule" }, new[] { "architecture.component", "design.component", "plan.component", "plan.module", "architecture.interface", "architecture.data-store", "experience.screen", "behaviour.flow", "domain.entity" }, 1, "governs", 1, "Governs", 1, false },
                    { new Guid("00000000-0000-0000-0000-00000000001d"), new[] { "security.role" }, new[] { "experience.screen", "architecture.interface", "domain.entity", "behaviour.flow", "architecture.data-store" }, 1, "grants", 1, "Grants", 1, false },
                    { new Guid("00000000-0000-0000-0000-00000000001e"), new[] { "strategy.persona", "architecture.external-system" }, new[] { "security.role" }, 1, "holds", 1, "Holds", 1, false },
                    { new Guid("00000000-0000-0000-0000-00000000001f"), new[] { "architecture.decision", "design.decision", "plan.decision", "architecture.component", "design.component", "plan.component", "plan.module", "specification.technical", "plan.specification" }, new[] { "domain.entity", "architecture.data-store", "architecture.component", "design.component", "plan.component", "plan.module" }, 1, "protects", 1, "Protects", 1, false },
                    { new Guid("00000000-0000-0000-0000-000000000020"), new[] { "governance.risk" }, new string[0], 1, "threatens", 1, "Threatens", 1, false },
                    { new Guid("00000000-0000-0000-0000-000000000021"), new[] { "architecture.decision", "design.decision", "plan.decision", "requirements.functional", "plan.requirement", "requirements.nonfunctional", "requirements.constraint", "plan.constraint", "plan.acceptance", "plan.criterion", "architecture.component", "design.component", "plan.component", "plan.module", "verification.test-case" }, new[] { "governance.risk" }, 1, "mitigates", 1, "Mitigates", 1, false },
                    { new Guid("00000000-0000-0000-0000-000000000022"), new[] { "architecture.decision", "design.decision", "plan.decision" }, new[] { "governance.open-question" }, 1, "resolves", 1, "Resolves", 1, false },
                    { new Guid("00000000-0000-0000-0000-000000000023"), new[] { "verification.test-case", "plan.test", "plan.test-case", "plan.verification" }, new[] { "requirements.functional", "plan.requirement", "requirements.nonfunctional", "requirements.constraint", "plan.constraint", "plan.acceptance", "plan.criterion", "domain.business-rule", "architecture.interface", "behaviour.state-machine", "behaviour.flow" }, 1, "verifies", 1, "Verifies", 1, false }
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DeleteData(
                table: "relation_types",
                keyColumn: "Id",
                keyValue: new Guid("00000000-0000-0000-0000-00000000000c"));

            migrationBuilder.DeleteData(
                table: "relation_types",
                keyColumn: "Id",
                keyValue: new Guid("00000000-0000-0000-0000-00000000000d"));

            migrationBuilder.DeleteData(
                table: "relation_types",
                keyColumn: "Id",
                keyValue: new Guid("00000000-0000-0000-0000-00000000000e"));

            migrationBuilder.DeleteData(
                table: "relation_types",
                keyColumn: "Id",
                keyValue: new Guid("00000000-0000-0000-0000-00000000000f"));

            migrationBuilder.DeleteData(
                table: "relation_types",
                keyColumn: "Id",
                keyValue: new Guid("00000000-0000-0000-0000-000000000010"));

            migrationBuilder.DeleteData(
                table: "relation_types",
                keyColumn: "Id",
                keyValue: new Guid("00000000-0000-0000-0000-000000000011"));

            migrationBuilder.DeleteData(
                table: "relation_types",
                keyColumn: "Id",
                keyValue: new Guid("00000000-0000-0000-0000-000000000012"));

            migrationBuilder.DeleteData(
                table: "relation_types",
                keyColumn: "Id",
                keyValue: new Guid("00000000-0000-0000-0000-000000000013"));

            migrationBuilder.DeleteData(
                table: "relation_types",
                keyColumn: "Id",
                keyValue: new Guid("00000000-0000-0000-0000-000000000014"));

            migrationBuilder.DeleteData(
                table: "relation_types",
                keyColumn: "Id",
                keyValue: new Guid("00000000-0000-0000-0000-000000000015"));

            migrationBuilder.DeleteData(
                table: "relation_types",
                keyColumn: "Id",
                keyValue: new Guid("00000000-0000-0000-0000-000000000016"));

            migrationBuilder.DeleteData(
                table: "relation_types",
                keyColumn: "Id",
                keyValue: new Guid("00000000-0000-0000-0000-000000000017"));

            migrationBuilder.DeleteData(
                table: "relation_types",
                keyColumn: "Id",
                keyValue: new Guid("00000000-0000-0000-0000-000000000018"));

            migrationBuilder.DeleteData(
                table: "relation_types",
                keyColumn: "Id",
                keyValue: new Guid("00000000-0000-0000-0000-000000000019"));

            migrationBuilder.DeleteData(
                table: "relation_types",
                keyColumn: "Id",
                keyValue: new Guid("00000000-0000-0000-0000-00000000001a"));

            migrationBuilder.DeleteData(
                table: "relation_types",
                keyColumn: "Id",
                keyValue: new Guid("00000000-0000-0000-0000-00000000001b"));

            migrationBuilder.DeleteData(
                table: "relation_types",
                keyColumn: "Id",
                keyValue: new Guid("00000000-0000-0000-0000-00000000001c"));

            migrationBuilder.DeleteData(
                table: "relation_types",
                keyColumn: "Id",
                keyValue: new Guid("00000000-0000-0000-0000-00000000001d"));

            migrationBuilder.DeleteData(
                table: "relation_types",
                keyColumn: "Id",
                keyValue: new Guid("00000000-0000-0000-0000-00000000001e"));

            migrationBuilder.DeleteData(
                table: "relation_types",
                keyColumn: "Id",
                keyValue: new Guid("00000000-0000-0000-0000-00000000001f"));

            migrationBuilder.DeleteData(
                table: "relation_types",
                keyColumn: "Id",
                keyValue: new Guid("00000000-0000-0000-0000-000000000020"));

            migrationBuilder.DeleteData(
                table: "relation_types",
                keyColumn: "Id",
                keyValue: new Guid("00000000-0000-0000-0000-000000000021"));

            migrationBuilder.DeleteData(
                table: "relation_types",
                keyColumn: "Id",
                keyValue: new Guid("00000000-0000-0000-0000-000000000022"));

            migrationBuilder.DeleteData(
                table: "relation_types",
                keyColumn: "Id",
                keyValue: new Guid("00000000-0000-0000-0000-000000000023"));

            migrationBuilder.DropColumn(
                name: "WithinFamily",
                table: "relation_types");

            migrationBuilder.UpdateData(
                table: "relation_types",
                keyColumn: "Id",
                keyValue: new Guid("00000000-0000-0000-0000-000000000003"),
                columns: new[] { "AllowedSourceTypeIds", "AllowedTargetTypeIds" },
                values: new object[] { new[] { "architecture.decision", "architecture.component", "architecture.interface", "specification.technical", "design.decision", "design.component", "plan.design", "plan.decision", "plan.specification", "plan.architecture" }, new[] { "requirements.functional", "requirements.nonfunctional", "requirements.constraint", "plan.requirement", "plan.constraint", "plan.acceptance", "plan.criterion" } });

            migrationBuilder.UpdateData(
                table: "relation_types",
                keyColumn: "Id",
                keyValue: new Guid("00000000-0000-0000-0000-000000000004"),
                columns: new[] { "AllowedSourceTypeIds", "AllowedTargetTypeIds" },
                values: new object[] { new[] { "architecture.component", "architecture.interface", "delivery.release", "delivery.deployment", "plan.implementation", "plan.component", "plan.module" }, new[] { "requirements.functional", "requirements.nonfunctional", "requirements.constraint", "specification.technical", "plan.requirement", "plan.constraint", "plan.specification" } });

            migrationBuilder.UpdateData(
                table: "relation_types",
                keyColumn: "Id",
                keyValue: new Guid("00000000-0000-0000-0000-000000000005"),
                columns: new[] { "AllowedSourceTypeIds", "AllowedTargetTypeIds" },
                values: new object[] { new[] { "learning.lesson", "experience.feedback", "plan.test", "plan.test-case", "plan.verification", "plan.evidence", "verification.test-case" }, new[] { "requirements.functional", "requirements.nonfunctional", "requirements.constraint", "plan.requirement", "plan.constraint", "plan.acceptance", "plan.criterion" } });

            migrationBuilder.UpdateData(
                table: "relation_types",
                keyColumn: "Id",
                keyValue: new Guid("00000000-0000-0000-0000-00000000000b"),
                column: "Direction",
                value: 1);
        }
    }
}
