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

    private const string Everything = "**";

    public static Answer Compare(string scope, IEnumerable<string> paths)
    {
        var parts = Parts(scope);
        var covers = parts.Select(Covers).ToArray();
        var outside = paths.Where(path => !covers.Any(covered => covered(path))).ToArray();
        return new Answer(outside, outside.Length == 0 || (parts.Length > 0 && parts.All(NamesFiles)));
    }

    /// <summary>
    /// Whether some file could be in both scopes, so that two agents would work on the same part. Wildcards are compared with each
    /// other too: "src/**/*.cs" and "src/Shop" overlap, "src/*.cs" and "src/*.md" do not. When it cannot be told, the answer is yes.
    /// </summary>
    public static bool Overlap(string one, string other)
    {
        var others = Parts(other).Select(Segments).ToArray();
        return Parts(one).Select(Segments).Any(mine => others.Any(theirs => Meet(mine, theirs)));
    }

    /// <summary>
    /// Why a scope cannot be held, or null when it can. Two agents are only kept apart when each scope says which files it means.
    /// </summary>
    public static string? Problem(string? scope)
    {
        var parts = Parts(scope ?? string.Empty);
        if (parts.Length == 0)
            return "Say which files and folders you will touch, separated by commas, for example src/Shop, tests/Shop.";
        if (parts.FirstOrDefault(part => part.Any(char.IsWhiteSpace)) is { } words)
            return $"\"{words}\" does not name a file or folder. Write files and folders separated by commas, for example src/Shop, tests/Shop, and ? for a space in a name.";
        if (parts.FirstOrDefault(part => part.Split('/').Contains("..")) is { } upwards)
            return $"\"{upwards}\" goes upwards. Write each file and folder from the root of the repository.";
        return null;
    }

    /// <summary>The scope's files and folders, each from the root of the repository. Some agents write "paths:" in front.</summary>
    private static string[] Parts(string scope) =>
        scope.Split([',', ';', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(part => Regex.Replace(part, "^paths?:", string.Empty, RegexOptions.IgnoreCase).Trim().Replace('\\', '/'))
            .Where(part => part.Length > 0)
            .ToArray();

    /// <summary>"src/Shop" and "*.md" can only be files. "checkout" may be a folder or a word for an area.</summary>
    private static bool NamesFiles(string part) => !part.Any(char.IsWhiteSpace) && part.AsSpan().IndexOfAny('/', '.', '*') >= 0;

    private static string Place(string part) =>
        string.Join('/', part.Split('/', StringSplitOptions.RemoveEmptyEntries).Where(segment => segment != "."));

    private static Func<string, bool> Covers(string part)
    {
        var place = Place(part);
        if (place is "" or "*" or Everything)
            return _ => true;
        if (place.AsSpan().IndexOfAny('*', '?') < 0)
            return path => path.Equals(place, StringComparison.OrdinalIgnoreCase) || path.StartsWith(place + "/", StringComparison.OrdinalIgnoreCase);

        // "src/**" also covers "src/a/b.cs", "src/*" the folders in src as well, and "**/*.cs" a file at the top.
        var pattern = Regex.Escape(place).Replace(@"\*\*/", "(?:.*/)?").Replace(@"\*\*", ".*").Replace(@"\*", "[^/]*").Replace(@"\?", "[^/]");
        // An agent writes the pattern, so it must not be able to make the match slow.
        var regex = new Regex($"^{pattern}(?:/.*)?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
        return path => regex.IsMatch(path);
    }

    /// <summary>
    /// The folders of a part one by one, and "**" for whatever is below it. A "**" inside a name, as in "src/**.cs", can stand for
    /// folders as well, so from there on everything counts.
    /// </summary>
    private static string[] Segments(string part)
    {
        var place = Place(part);
        if (place is "" or "*")
            return [Everything];
        var segments = place.ToUpperInvariant().Split('/');
        var mixed = Array.FindIndex(segments, segment => segment.Contains(Everything, StringComparison.Ordinal) && segment != Everything);
        return [.. mixed < 0 ? segments : segments[..mixed], Everything];
    }

    /// <summary>Whether one path can follow both. "**" stands for any number of folders.</summary>
    private static bool Meet(string[] one, string[] other) =>
        Common(one.Length, other.Length, i => one[i] == Everything, j => other[j] == Everything, (i, j) => MeetName(one[i], other[j]));

    /// <summary>Whether one name can match both, where "*" stands for any characters and "?" for one.</summary>
    private static bool MeetName(string one, string other) =>
        Common(one.Length, other.Length, i => one[i] == '*', j => other[j] == '*', (i, j) => one[i] == other[j] || one[i] == '?' || other[j] == '?');

    /// <summary>
    /// Two patterns next to each other, from the end to the start: the rest of both can be the same when both are used up, when a
    /// wildcard takes nothing or one more, or when the next pieces match. It takes as long as the one pattern times the other, whatever an agent writes.
    /// </summary>
    private static bool Common(int one, int other, Func<int, bool> wildOne, Func<int, bool> wildOther, Func<int, int, bool> same)
    {
        var rest = new bool[one + 1, other + 1];
        for (var i = one; i >= 0; i--)
            for (var j = other; j >= 0; j--)
                rest[i, j] = (i, j) switch
                {
                    _ when i == one && j == other => true,
                    _ when i < one && wildOne(i) => rest[i + 1, j] || (j < other && rest[i, j + 1]),
                    _ when j < other && wildOther(j) => rest[i, j + 1] || (i < one && rest[i + 1, j]),
                    _ when i < one && j < other => same(i, j) && rest[i + 1, j + 1],
                    _ => false,
                };
        return rest[0, 0];
    }
}
