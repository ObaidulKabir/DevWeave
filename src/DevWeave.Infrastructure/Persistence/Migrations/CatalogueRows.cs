using System.Globalization;
using Microsoft.EntityFrameworkCore.Migrations;

namespace DevWeave.Infrastructure.Persistence.Migrations;

/// <summary>
/// Adds platform catalogue rows (types, schemas, relations) without failing on an installation that registered one of the
/// same name by hand. Its items depend on its own row, so that row is kept and only the rest is added. An insert that
/// failed instead would keep the API from starting, because the API applies its migrations first.
/// </summary>
internal static class CatalogueRows
{
    public static void InsertUnlessRegistered(this MigrationBuilder migrationBuilder, string table, string[] columns, object[,] rows)
    {
        var names = string.Join(", ", columns.Select(column => $"\"{column}\""));
        for (var row = 0; row < rows.GetLength(0); row++)
        {
            var values = string.Join(", ", Enumerable.Range(0, columns.Length).Select(column => Literal(rows[row, column])));
            migrationBuilder.Sql($"INSERT INTO {table} ({names}) VALUES ({values}) ON CONFLICT DO NOTHING;");
        }
    }

    private static string Literal(object value) => value switch
    {
        string text => $"'{text.Replace("'", "''", StringComparison.Ordinal)}'",
        string[] texts => $"ARRAY[{string.Join(", ", texts.Select(Literal))}]::text[]",
        Guid id => $"'{id:D}'",
        DateTimeOffset time => $"TIMESTAMPTZ '{time.UtcDateTime.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)}+00'",
        bool flag => flag ? "TRUE" : "FALSE",
        int number => number.ToString(CultureInfo.InvariantCulture),
        _ => throw new NotSupportedException($"No SQL literal for {value.GetType()}."),
    };
}
