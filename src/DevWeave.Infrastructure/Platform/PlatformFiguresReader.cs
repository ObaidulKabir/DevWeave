using DevWeave.Application.Platform;
using DevWeave.Domain.Knowledge;
using DevWeave.Domain.Lifecycle;
using Microsoft.Extensions.Configuration;
using Npgsql;

namespace DevWeave.Infrastructure.Platform;

/// <summary>
/// Reads the platform figures as the database role <c>devweave_platform</c> (ADR-006), which may read names, states and times
/// and nothing else. The role is taken on for one read-only transaction and given up with it.
/// </summary>
public sealed class PlatformFiguresReader(IConfiguration configuration) : IPlatformFigures
{
    private const string Role = "devweave_platform";

    private static readonly string TenantsSql = """
        SELECT t."Id", t."Name", t."CreatedAt",
               (SELECT count(*) FROM memberships m WHERE m."TenantId" = t."Id" AND m."Status" = 2)::int,
               (SELECT count(*) FROM projects p WHERE p."TenantId" = t."Id" AND NOT p."IsDeleted")::int,
               GREATEST(
                   (SELECT max(w."UpdatedAt") FROM work_items w WHERE w."TenantId" = t."Id"),
                   (SELECT max(k."CreatedAt") FROM knowledge_items k WHERE k."TenantId" = t."Id"),
                   (SELECT max(r."LastHeartbeatAt") FROM agent_runtime_instances r WHERE r."TenantId" = t."Id"))
        FROM tenants t
        ORDER BY t."Name", t."Id"
        """;

    // Work is open until it is approved or dropped, stuck when its agent said blocked or failed, and waits to be checked when an
    // agent said it is finished and nobody has approved it yet.
    private static readonly string ProjectsSql = $"""
        SELECT p."TenantId", p."Id", p."Name",
               EXISTS (SELECT 1 FROM plan_baselines b WHERE b."ProjectId" = p."Id"),
               count(w."Id") FILTER (WHERE w."PlannedState" <> {(int)PlannedWorkState.Cancelled} AND w."ApprovalState" <> {(int)WorkApprovalState.Approved})::int,
               count(w."Id") FILTER (WHERE w."PlannedState" <> {(int)PlannedWorkState.Cancelled} AND w."ReportedState" IN ({(int)ReportedExecutionState.Blocked}, {(int)ReportedExecutionState.Failed}))::int,
               count(w."Id") FILTER (WHERE w."PlannedState" <> {(int)PlannedWorkState.Cancelled} AND w."ReportedState" = {(int)ReportedExecutionState.Completed} AND w."ApprovalState" <> {(int)WorkApprovalState.Approved})::int,
               (SELECT count(*) FROM knowledge_items k WHERE k."ProjectId" = p."Id" AND k."State" = {(int)InfoState.Proposed})::int,
               LEAST(
                   min(w."UpdatedAt") FILTER (WHERE w."PlannedState" <> {(int)PlannedWorkState.Cancelled} AND w."ReportedState" = {(int)ReportedExecutionState.Completed} AND w."ApprovalState" <> {(int)WorkApprovalState.Approved}),
                   (SELECT min(k."CreatedAt") FROM knowledge_items k WHERE k."ProjectId" = p."Id" AND k."State" = {(int)InfoState.Proposed})),
               (SELECT max(r."LastHeartbeatAt") FROM agent_runtime_instances r WHERE r."ProjectId" = p."Id"),
               (SELECT count(DISTINCT t."WorkItemId") FROM work_item_transitions t
                  WHERE t."ProjectId" = p."Id" AND t."Dimension" = {(int)WorkItemTransitionDimension.Approval}
                    AND t."ToState" = '{WorkApprovalState.Approved}' AND t."RecordedAt" >= now() - interval '30 days')::int
        FROM projects p
        LEFT JOIN work_items w ON w."ProjectId" = p."Id"
        WHERE NOT p."IsDeleted"
        GROUP BY p."TenantId", p."Id", p."Name"
        ORDER BY p."Name", p."Id"
        """;

    public async Task<PlatformFigures> ReadAsync(CancellationToken ct = default)
    {
        var connectionString = configuration.GetConnectionString("DevWeave")
            ?? throw new InvalidOperationException("ConnectionStrings:DevWeave is not set.");
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);
        await using (var take = new NpgsqlCommand($"SET TRANSACTION READ ONLY; SET LOCAL ROLE {Role};", connection, transaction))
            await take.ExecuteNonQueryAsync(ct);

        var tenants = new List<TenantFigures>();
        await using (var command = new NpgsqlCommand(TenantsSql, connection, transaction))
        await using (var reader = await command.ExecuteReaderAsync(ct))
        {
            while (await reader.ReadAsync(ct))
                tenants.Add(new TenantFigures(reader.GetGuid(0), reader.GetString(1), reader.GetFieldValue<DateTimeOffset>(2),
                    reader.GetInt32(3), reader.GetInt32(4), Time(reader, 5)));
        }

        var projects = new List<ProjectFigures>();
        await using (var command = new NpgsqlCommand(ProjectsSql, connection, transaction))
        await using (var reader = await command.ExecuteReaderAsync(ct))
        {
            while (await reader.ReadAsync(ct))
                projects.Add(new ProjectFigures(reader.GetGuid(0), reader.GetGuid(1), reader.GetString(2), reader.GetBoolean(3),
                    reader.GetInt32(4), reader.GetInt32(5), reader.GetInt32(6), reader.GetInt32(7), Time(reader, 8), Time(reader, 9), reader.GetInt32(10)));
        }

        await transaction.RollbackAsync(ct);
        return new PlatformFigures(tenants, projects);
    }

    private static DateTimeOffset? Time(NpgsqlDataReader reader, int column) =>
        reader.IsDBNull(column) ? null : reader.GetFieldValue<DateTimeOffset>(column);
}
