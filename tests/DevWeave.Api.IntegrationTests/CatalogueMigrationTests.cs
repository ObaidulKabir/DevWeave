using DevWeave.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;

namespace DevWeave.Api.IntegrationTests;

/// <summary>
/// The API does not start until its migrations succeed, so a catalogue migration must not fail on an installation that
/// registered a type of the same name by hand. That installation keeps its own type; everything else is added.
/// </summary>
public sealed class CatalogueMigrationTests
{
    private const string BeforeCoreTypes = "20261205201144_PublishKnowledgeTemplates11";

    [Fact]
    public async Task Core_types_are_added_around_a_type_the_installation_already_registered()
    {
        using var factory = new IdentityTestFactory();
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<DevWeaveDbContext>();
        await db.GetService<IRelationalDatabaseCreator>().CreateAsync();
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync(BeforeCoreTypes);

        await db.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO schema_definitions ("Id", "Namespace", "Version", "Owner", "Description", "Status", "Document", "CreatedAt", "PublishedAt")
            VALUES ('11111111-1111-4111-8111-111111111111', 'domain.entity', '1.0', 'acme', 'Our own entity', 2, '{{"type":"object"}}', now(), now());
            INSERT INTO knowledge_type_definitions ("TypeId", "Owner", "Description", "StorageKind", "LifecyclePolicy", "DefaultClassification", "IsCanonical", "MigrationStrategy", "CreatedAt")
            VALUES ('domain.entity', 'acme', 'Our own entity', 1, 'independent-review-verification-currency', 2, FALSE, 'custom-schema; retain-across-versions', now());
            """);

        await migrator.MigrateAsync();

        Assert.Empty(await db.Database.GetPendingMigrationsAsync());
        Assert.Equal("acme", await Scalar(db, """SELECT "Owner" AS "Value" FROM schema_definitions WHERE "Namespace" = 'domain.entity' AND "Version" = '1.0'"""));
        Assert.Equal("acme", await Scalar(db, """SELECT "Owner" AS "Value" FROM knowledge_type_definitions WHERE "TypeId" = 'domain.entity'"""));
        Assert.Equal("platform", await Scalar(db, """SELECT "Owner" AS "Value" FROM schema_definitions WHERE "Namespace" = 'strategy.persona' AND "Version" = '1.0'"""));

        // Going back removes what the migration added and leaves the installation's own type alone.
        await migrator.MigrateAsync(BeforeCoreTypes);
        Assert.Equal("acme", await Scalar(db, """SELECT "Owner" AS "Value" FROM schema_definitions WHERE "Namespace" = 'domain.entity'"""));
        Assert.Equal("acme", await Scalar(db, """SELECT "Owner" AS "Value" FROM knowledge_type_definitions WHERE "TypeId" = 'domain.entity'"""));
        Assert.Null(await Scalar(db, """SELECT "Owner" AS "Value" FROM schema_definitions WHERE "Namespace" = 'strategy.persona'"""));
    }

    private static Task<string?> Scalar(DevWeaveDbContext db, string sql) =>
        db.Database.SqlQueryRaw<string?>(sql).SingleOrDefaultAsync();
}
