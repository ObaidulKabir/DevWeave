using System.Text.RegularExpressions;

namespace DevWeave.Domain.Coordination;

/// <summary>
/// What a lease's scope says about files (ADR-003, control C). Agents write the scope themselves: files and folders separated by
/// commas, also with wildcards, as in "src/Shop, tests/**/*.cs". It can also be a word for an area, and then nobody can say from it
/// which files are meant.
/// </summary>
public static class LeaseScope
{
    /// <param name="Outside">The files that are not inside the scope.</param>
    /// <param name="Certain">False when the scope has a word in it that may stand for the files that were not found.</param>
    public sealed record Answer(IReadOnlyList<string> Outside, bool Certain);

    public static Answer Compare(string scope, IEnumerable<string> paths)
    {
        var parts = scope.Split([',', ';', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var covers = parts.Select(Covers).ToArray();
        var outside = paths.Where(path => !covers.Any(covered => covered(path))).ToArray();
        return new Answer(outside, outside.Length == 0 || (parts.Length > 0 && parts.All(NamesFiles)));
    }

    /// <summary>"src/Shop" and "*.md" can only be files. "checkout" may be a folder or a word for an area.</summary>
    private static bool NamesFiles(string part) => !part.Any(char.IsWhiteSpace) && part.AsSpan().IndexOfAny('/', '.', '*') >= 0;

    private static Func<string, bool> Covers(string part)
    {
        var place = part.Replace('\\', '/');
        while (place.StartsWith("./", StringComparison.Ordinal))
            place = place[2..];
        place = place.Trim('/');
        if (place is "" or "." or "*" or "**")
            return _ => true;
        if (place.AsSpan().IndexOfAny('*', '?') < 0)
            return path => path.Equals(place, StringComparison.OrdinalIgnoreCase) || path.StartsWith(place + "/", StringComparison.OrdinalIgnoreCase);

        // "src/**" also covers "src/a/b.cs", "src/*" the folders in src as well, and "**/*.cs" a file at the top.
        var pattern = Regex.Escape(place).Replace(@"\*\*/", "(?:.*/)?").Replace(@"\*\*", ".*").Replace(@"\*", "[^/]*").Replace(@"\?", "[^/]");
        // An agent writes the pattern, so it must not be able to make the match slow.
        var regex = new Regex($"^{pattern}(?:/.*)?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
        return path => regex.IsMatch(path);
    }
}
