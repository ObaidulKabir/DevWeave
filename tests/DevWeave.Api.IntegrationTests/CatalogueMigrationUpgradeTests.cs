using DevWeave.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;

namespace DevWeave.Api.IntegrationTests;

/// <summary>
/// Upgrading a database that already holds data, not only a fresh one. A schema namespace published in two versions
/// with different descriptions once made the canonical catalogue migration insert two rows for one type and fail,
/// which stopped an existing installation from starting.
/// </summary>
public sealed class CatalogueMigrationUpgradeTests
{
    private const string BeforeCatalogue = "20261120222645_ProjectGraphJournalAndBaselineV2";
    private const string Catalogue = "20261120223440_CanonicalKnowledgeCatalogue";

    private static string ConnectionString(string database) => new NpgsqlConnectionStringBuilder
    {
        Host = Environment.GetEnvironmentVariable("DEVWEAVE_TEST_DB_HOST") ?? "localhost",
        Port = int.TryParse(Environment.GetEnvironmentVariable("DEVWEAVE_TEST_DB_PORT"), out var port) ? port : 5433,
        Database = database,
        Username = Environment.GetEnvironmentVariable("DEVWEAVE_TEST_DB_USER") ?? "devweave",
        Password = Environment.GetEnvironmentVariable("DEVWEAVE_TEST_DB_PASSWORD") ?? "change-me-locally",
        // The whole suite creates and drops many scratch databases on this one local server at once; give a
        // DDL statement real headroom instead of the 15s client default so this test doesn't flake under that load.
        Timeout = 60,
        CommandTimeout = 60,
    }.ConnectionString;

    private static async Task ExecuteAsync(string database, string sql)
    {
        await using var connection = new NpgsqlConnection(ConnectionString(database));
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection) { CommandTimeout = 60 };
        await command.ExecuteNonQueryAsync();
    }

    [Fact]
    public async Task A_namespace_published_in_several_versions_becomes_one_knowledge_type_described_by_its_newest_version()
    {
        var database = $"devweave_mig_{Guid.NewGuid():N}";
        await ExecuteAsync("postgres", $"CREATE DATABASE \"{database}\"");
        try
        {
            var options = new DbContextOptionsBuilder<DevWeaveDbContext>().UseNpgsql(ConnectionString(database)).Options;
            await using (var db = new DevWeaveDbContext(options))
                await db.GetService<IMigrator>().MigrateAsync(BeforeCatalogue);

            // An installation that published its own type twice, changing the description in the second version.
            await ExecuteAsync(database, """
                INSERT INTO schema_definitions ("Id", "Namespace", "Version", "Owner", "Description", "Status", "Document", "CreatedAt", "PublishedAt")
                VALUES
                  (gen_random_uuid(), 'design.decision', '1.0', 'pilot', 'Pilot design decision schema', 2, '{"type":"object"}', TIMESTAMPTZ '2026-11-10 00:00:00+00', TIMESTAMPTZ '2026-11-10 00:00:00+00'),
                  (gen_random_uuid(), 'design.decision', '1.1', 'pilot', 'Design decision with rationale', 2, '{"type":"object"}', TIMESTAMPTZ '2026-11-15 00:00:00+00', TIMESTAMPTZ '2026-11-15 00:00:00+00');
                """);

            await using (var db = new DevWeaveDbContext(options))
                await db.GetService<IMigrator>().MigrateAsync(Catalogue);

            await using var connection = new NpgsqlConnection(ConnectionString(database));
            await connection.OpenAsync();
            await using var command = new NpgsqlCommand(
                "SELECT \"Description\" FROM knowledge_type_definitions WHERE \"TypeId\" = 'design.decision'", connection);
            var descriptions = new List<string>();
            await using (var reader = await command.ExecuteReaderAsync())
            {
                while (await reader.ReadAsync())
                    descriptions.Add(reader.GetString(0));
            }

            Assert.Equal("Design decision with rationale", Assert.Single(descriptions));
        }
        finally
        {
            NpgsqlConnection.ClearAllPools();
            await ExecuteAsync("postgres", $"DROP DATABASE IF EXISTS \"{database}\" WITH (FORCE)");
        }
    }
}
