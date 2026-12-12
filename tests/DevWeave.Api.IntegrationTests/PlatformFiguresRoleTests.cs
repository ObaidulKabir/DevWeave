using Npgsql;
using Xunit;

namespace DevWeave.Api.IntegrationTests;

/// <summary>
/// The role the platform figures are read with (ADR-006) sees every tenant, but only names, states and times. The database
/// refuses it everything else, so no content can be read through it by any query.
/// </summary>
public sealed class PlatformFiguresRoleTests : IClassFixture<IdentityTestFactory>
{
    private const string Role = "devweave_platform";

    private readonly IdentityTestFactory _factory;

    public PlatformFiguresRoleTests(IdentityTestFactory factory)
    {
        _factory = factory;
        _factory.PrepareDatabase();
    }

    // The whole of what it may read. A new column here is a decision, so this list has to be changed on purpose.
    private static readonly string[] Readable =
    [
        "agent_runtime_instances.LastHeartbeatAt", "agent_runtime_instances.ProjectId", "agent_runtime_instances.TenantId",
        "knowledge_items.CreatedAt", "knowledge_items.ProjectId", "knowledge_items.State", "knowledge_items.TenantId",
        "memberships.Status", "memberships.TenantId",
        "plan_baselines.CreatedAt", "plan_baselines.ProjectId", "plan_baselines.TenantId",
        "projects.CreatedAt", "projects.Id", "projects.IsDeleted", "projects.Name", "projects.Status", "projects.TenantId",
        "tenants.CreatedAt", "tenants.Id", "tenants.Name",
        "work_item_transitions.Dimension", "work_item_transitions.ProjectId", "work_item_transitions.RecordedAt", "work_item_transitions.TenantId",
        "work_item_transitions.ToState", "work_item_transitions.WorkItemId",
        "work_items.ApprovalState", "work_items.Id", "work_items.PlannedState", "work_items.ProjectId", "work_items.ReportedState", "work_items.TenantId", "work_items.UpdatedAt",
    ];

    [Fact]
    public async Task It_may_read_these_columns_and_nothing_else_and_write_nothing()
    {
        await using var database = await OpenAsync();
        var columns = await ReadAsync(database,
            $"""SELECT table_schema || '.' || table_name || '.' || column_name || ':' || privilege_type FROM information_schema.column_privileges WHERE grantee = '{Role}'""");
        Assert.Equal(Readable.Select(column => $"public.{column}:SELECT").Order(StringComparer.Ordinal), columns.Order(StringComparer.Ordinal));
        Assert.Empty(await ReadAsync(database, $"""SELECT table_name FROM information_schema.table_privileges WHERE grantee = '{Role}'"""));
        Assert.Equal(["f"], await ReadAsync(database, $"""SELECT CASE WHEN rolsuper OR rolbypassrls OR rolcreatedb OR rolcreaterole OR rolcanlogin THEN 't' ELSE 'f' END FROM pg_roles WHERE rolname = '{Role}'"""));
        Assert.Empty(await ReadAsync(database, $"""SELECT m.rolname FROM pg_auth_members a JOIN pg_roles r ON r.oid = a.member JOIN pg_roles m ON m.oid = a.roleid WHERE r.rolname = '{Role}'"""));
    }

    [Fact]
    public async Task It_sees_the_names_of_every_tenant_and_project_and_is_refused_their_content()
    {
        var tenants = new[] { Guid.NewGuid(), Guid.NewGuid() };
        await using (var owner = await OpenAsync())
        {
            foreach (var tenant in tenants)
            {
                await ExecuteAsync(owner, $"""
                    INSERT INTO tenants ("Id", "Name", "CreatedAt") VALUES ('{tenant}', 'Figures {tenant:N}', now());
                    """);
            }
        }

        await using var platform = await OpenAsync();
        await ExecuteAsync(platform, $"SET ROLE {Role};");

        var names = await ReadAsync(platform, """SELECT "Name" FROM tenants""");
        Assert.All(tenants, tenant => Assert.Contains($"Figures {tenant:N}", names));
        // Reads across tenants, with no tenant chosen.
        _ = await ReadAsync(platform, """SELECT p."Name" FROM projects p JOIN work_items w ON w."ProjectId" = p."Id" """);

        foreach (var refused in new[]
        {
            """SELECT * FROM projects""",
            """SELECT "Description" FROM projects""",
            """SELECT "Title" FROM work_items""",
            """SELECT "Title" FROM knowledge_items""",
            """SELECT "PrincipalId" FROM memberships""",
            """SELECT "Email" FROM principals""",
            """SELECT "Content" FROM knowledge_revisions""",
            """SELECT "Reason" FROM work_item_transitions""",
            """SELECT "Goal" FROM plan_baselines""",
            """SELECT 1 FROM evidence""",
            """SELECT 1 FROM coordination_messages""",
            """SELECT 1 FROM artifacts""",
            """UPDATE projects SET "Name" = 'x' """,
            """DELETE FROM work_items""",
        })
        {
            var error = await Record.ExceptionAsync(() => ExecuteAsync(platform, refused));
            Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, Assert.IsType<PostgresException>(error).SqlState);
        }
    }

    [Fact]
    public async Task The_application_role_reads_only_its_own_tenant_as_before()
    {
        await using var app = await OpenAsync();
        await ExecuteAsync(app, "SET ROLE devweave_app;");
        Assert.Empty(await ReadAsync(app, """SELECT "Name" FROM projects"""));
        Assert.Equal(["f"], await ReadAsync(app, $"""SELECT CASE WHEN pg_has_role('devweave_app', '{Role}', 'member') THEN 't' ELSE 'f' END"""));
    }

    private async Task<NpgsqlConnection> OpenAsync()
    {
        // No pooling: a role taken on in one test must not be seen by another.
        var connection = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(_factory.ConnectionString) { Pooling = false }.ConnectionString);
        await connection.OpenAsync();
        return connection;
    }

    private static async Task ExecuteAsync(NpgsqlConnection connection, string sql)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }

    private static async Task<List<string>> ReadAsync(NpgsqlConnection connection, string sql)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        await using var reader = await command.ExecuteReaderAsync();
        var rows = new List<string>();
        while (await reader.ReadAsync())
            rows.Add(reader.GetString(0));
        return rows;
    }
}
