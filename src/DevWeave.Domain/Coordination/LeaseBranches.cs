using System.Text.RegularExpressions;

namespace DevWeave.Domain.Coordination;

/// <summary>
/// The branch that belongs to a lease (ADR-003, control A), for example devweave/W-12-1f3a9c2e. It names the work, so that a pull
/// request from it is found, and ends in the beginning of the lease's id, so that two leases never share one. The lease's fence is
/// not in it: anybody can read a branch name, and the fence is what lets a holder renew.
/// </summary>
public static partial class LeaseBranches
{
    public const string Prefix = "devweave/";
    private const int MaxNamed = 3;
    private const int MaxName = 80;

    /// <param name="workKeys">The planned work the package delivers. With more than a few, the package is named instead.</param>
    public static string NameFor(LeaseId lease, IReadOnlyList<string> workKeys, string packageKey)
    {
        var name = Safe(workKeys.Count is > 0 and <= MaxNamed ? string.Join('-', workKeys) : packageKey);
        return $"{Prefix}{(name.Length == 0 ? "work" : name)}-{lease.Value.ToString("N")[..8]}";
    }

    public static bool LooksLikeOne(string branch) => branch.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase);

    /// <summary>Git does not allow everything in a branch name that a key can have.</summary>
    private static string Safe(string name)
    {
        var safe = Dots().Replace(NotAllowed().Replace(name, "-"), ".").Trim('-', '.');
        return safe.Length <= MaxName ? safe : safe[..MaxName].Trim('-', '.');
    }

    [GeneratedRegex("[^A-Za-z0-9._-]+")]
    private static partial Regex NotAllowed();

    [GeneratedRegex(@"\.{2,}")]
    private static partial Regex Dots();
}
