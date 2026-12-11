using System.Text.RegularExpressions;
using DevWeave.Domain.Lifecycle;

namespace DevWeave.Application.SourceControl;

/// <summary>Finds the work a pull request is for. Its branch name or its title names the work by key, in capitals or not.</summary>
public static class WorkReferences
{
    /// <summary>What to write so that the work is found. A key that is only letters is an ordinary word too, so it goes in brackets.</summary>
    public static string Mark(string key) => key.All(char.IsLetter) ? $"[{key}]" : key;

    /// <summary>
    /// The work named in the texts. W-1 is not found in W-12, and where one key is the beginning of another, as in WEB-1 and
    /// WEB-1-A, the longer one is meant.
    /// </summary>
    public static IReadOnlyList<WorkItemId> Find(IEnumerable<WorkItem> work, params string[] texts)
    {
        var byLength = work.OrderByDescending(item => item.Key.Length).ToArray();
        var found = new HashSet<WorkItemId>();
        foreach (var text in texts)
        {
            var left = text;
            foreach (var item in byLength)
            {
                var pattern = new Regex($@"(?<![\p{{L}}\p{{Nd}}]){Regex.Escape(Mark(item.Key))}(?![\p{{L}}\p{{Nd}}])",
                    RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
                var without = pattern.Replace(left, " ");
                if (without == left)
                    continue;
                found.Add(item.Id);
                left = without;
            }
        }
        return found.ToArray();
    }
}
