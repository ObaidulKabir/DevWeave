namespace DevWeave.Mcp.Protocol;

/// <summary>
/// An MCP tool call was refused because the calling agent has no active grant that covers the tool for
/// the project. It maps to the same -32003 forbidden error as any other authorization refusal, and adds
/// the reason and what the agent needs so it can tell an owner exactly what to fix.
/// </summary>
public sealed class McpMissingGrantException : Exception
{
    public McpMissingGrantException(
        string message,
        string reason,
        IReadOnlyList<string> requiredCapabilities,
        IReadOnlyList<string> activeCapabilities,
        string hint)
        : base(message)
    {
        Reason = reason;
        RequiredCapabilities = requiredCapabilities;
        ActiveCapabilities = activeCapabilities;
        Hint = hint;
    }

    /// <summary>One of pending-approval, expired, revoked, other-project or not-granted.</summary>
    public string Reason { get; }

    /// <summary>Capabilities that would allow the tool; any one of them is enough.</summary>
    public IReadOnlyList<string> RequiredCapabilities { get; }

    /// <summary>Capabilities the agent does hold on this project, for comparison.</summary>
    public IReadOnlyList<string> ActiveCapabilities { get; }

    /// <summary>What a tenant Owner or Admin should do about it.</summary>
    public string Hint { get; }
}
