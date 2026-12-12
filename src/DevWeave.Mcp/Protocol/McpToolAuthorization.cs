using DevWeave.Application.Abstractions;
using DevWeave.Domain.Agents;
using DevWeave.Domain.Identity;
using DevWeave.Domain.Projects;

namespace DevWeave.Mcp.Protocol;

/// <summary>
/// Maps MCP tools to required agent capabilities so Planning and Execution principals stay separated.
/// </summary>
public static class McpToolAuthorization
{
    private static readonly Dictionary<string, AgentCapability[]> RequiredCapabilities = new(StringComparer.Ordinal)
    {
        ["read_plan_outline"] = [AgentCapability.ReadKnowledge],
        ["propose_plan_expansion"] = [AgentCapability.WriteKnowledge],
        ["propose_work_item"] = [AgentCapability.WriteKnowledge],
        ["list_relations"] = [AgentCapability.ReadKnowledge],
        ["get_implementation_bundle"] = [AgentCapability.ReadKnowledge],
        ["propose_relations"] = [AgentCapability.WriteKnowledge],
        ["list_knowledge_questions"] = [AgentCapability.ReadKnowledge, AgentCapability.WriteKnowledge],
        ["answer_knowledge_question"] = [AgentCapability.WriteKnowledge],
        ["propose_initial_plan"] = [AgentCapability.WriteKnowledge],
        ["list_codebase_targets"] = [AgentCapability.ReadKnowledge, AgentCapability.ExecuteWorkflow],
        ["register_codebase_target"] = [AgentCapability.WriteKnowledge],
        ["list_schemas"] = [AgentCapability.ReadKnowledge],
        ["get_template"] = [AgentCapability.ReadKnowledge, AgentCapability.WriteKnowledge],
        // Plan-import authors need the active relation vocabulary even when they do not traverse edges.
        ["list_relation_types"] = [AgentCapability.TraverseRelations, AgentCapability.WriteKnowledge],
        ["list_work_items"] = [AgentCapability.ReadKnowledge],
        ["get_project_metrics"] = [AgentCapability.ReadKnowledge],
        // Execution agents report the work they hold (checked in the handler); planning agents may report any work.
        ["report_work_item"] = [AgentCapability.WriteKnowledge, AgentCapability.ExecuteWorkflow],
        ["update_work_item_plan_state"] = [AgentCapability.WriteKnowledge],
        // Execution agents take work through the lease path; planning agents report it. Either may claim the next ready item.
        ["claim_next_ready_work_item"] = [AgentCapability.ExecuteWorkflow, AgentCapability.WriteKnowledge],
        ["heartbeat_work_item"] = [AgentCapability.ExecuteWorkflow, AgentCapability.WriteKnowledge],
        ["release_work_item"] = [AgentCapability.ExecuteWorkflow, AgentCapability.WriteKnowledge],
        // Only for work the agent took (checked in the handler). Accepting a result stays with a person.
        ["record_test_result"] = [AgentCapability.ExecuteWorkflow, AgentCapability.WriteKnowledge],
        ["resolve_spec"] = [AgentCapability.ReadKnowledge],
        ["get_effective_spec"] = [AgentCapability.ReadKnowledge],
        ["list_spec_topics"] = [AgentCapability.ReadKnowledge],
        ["get_spec_catalog"] = [AgentCapability.ReadKnowledge],
        ["list_spec_options"] = [AgentCapability.ReadKnowledge],
        ["next_open_topics"] = [AgentCapability.ReadKnowledge],
        ["get_spec_pack_upgrades"] = [AgentCapability.ReadKnowledge],
        ["propose_spec_profile"] = [AgentCapability.WriteKnowledge],
        ["propose_spec_overlay"] = [AgentCapability.WriteKnowledge],
        ["propose_spec_decision"] = [AgentCapability.WriteKnowledge],

        ["send_project_message"] = [AgentCapability.ExecuteWorkflow],
        ["send_message"] = [AgentCapability.ExecuteWorkflow],
        ["read_messages_after_cursor"] = [AgentCapability.ExecuteWorkflow],
        ["list_messages"] = [AgentCapability.ExecuteWorkflow],
        ["acknowledge_messages"] = [AgentCapability.ExecuteWorkflow],
        ["notify_messages"] = [AgentCapability.ExecuteWorkflow],
        ["accept_messages"] = [AgentCapability.ExecuteWorkflow],
        ["get_message_delivery"] = [AgentCapability.ExecuteWorkflow],
        ["open_channel"] = [AgentCapability.ExecuteWorkflow],
        ["list_channels"] = [AgentCapability.ExecuteWorkflow],
        ["get_source_control_rules"] = [AgentCapability.ReadKnowledge, AgentCapability.ExecuteWorkflow],
        ["register_runtime"] = [AgentCapability.ExecuteWorkflow],
        ["heartbeat_lease"] = [AgentCapability.ExecuteWorkflow],
        ["request_assignment"] = [AgentCapability.ExecuteWorkflow],
        ["get_plan_status"] = [AgentCapability.ExecuteWorkflow],
        ["list_work_packages"] = [AgentCapability.ExecuteWorkflow],
        ["get_work_status"] = [AgentCapability.ExecuteWorkflow],
        ["create_work_package"] = [AgentCapability.ExecuteWorkflow],
        ["list_ready_work"] = [AgentCapability.ExecuteWorkflow],
        ["release_lease"] = [AgentCapability.ExecuteWorkflow],
        ["submit_change_set"] = [AgentCapability.ExecuteWorkflow],
        ["report_workthrough"] = [AgentCapability.ExecuteWorkflow],
        ["confirm_design_read"] = [AgentCapability.ExecuteWorkflow],
        ["request_integration"] = [AgentCapability.ExecuteWorkflow],
        ["get_plan_baseline"] = [AgentCapability.ExecuteWorkflow],
    };

    public static bool TryGetRequiredCapabilities(string toolName, out AgentCapability[] capabilities) =>
        RequiredCapabilities.TryGetValue(toolName, out capabilities!);

    public static async Task EnsureCanCallAsync(
        IAgentGrantRepository grants,
        TenantId tenant,
        ProjectId project,
        PrincipalId agent,
        string toolName,
        CancellationToken ct)
    {
        if (!TryGetRequiredCapabilities(toolName, out var required))
            throw new InvalidOperationException($"Unknown tool: {toolName}");

        await EnsureHasGrantAsync(grants, tenant, project, agent, $"Tool '{toolName}'", required, ct);
    }

    /// <summary>
    /// The rule every agent call is held to, through MCP or REST: an active grant on this project for at
    /// least one of <paramref name="required"/>. <paramref name="subject"/> names the tool or route in the
    /// refusal, for example <c>Tool 'submit_change_set'</c>.
    /// </summary>
    public static async Task EnsureHasGrantAsync(
        IAgentGrantRepository grants,
        TenantId tenant,
        ProjectId project,
        PrincipalId agent,
        string subject,
        IReadOnlyCollection<AgentCapability> required,
        CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var all = await grants.ListForAgentAsync(tenant, agent, ct);
        var allowed = all.Any(g => g.IsActive(now) && g.CoversProject(project) && required.Contains(g.Capability));
        if (allowed)
            return;

        throw DescribeMissingGrant(subject, required, all, project, now);
    }

    /// <summary>
    /// Works out why no grant allows the call, so the refusal says what to fix instead of only that access
    /// is denied. Only the calling agent's own grants are described, which it can already discover.
    /// </summary>
    private static McpMissingGrantException DescribeMissingGrant(
        string subject,
        IReadOnlyCollection<AgentCapability> required,
        IReadOnlyList<AgentGrant> all,
        ProjectId project,
        DateTimeOffset now)
    {
        var needed = string.Join(" or ", required);
        var forTool = all.Where(g => required.Contains(g.Capability)).ToList();
        var forProject = forTool.Where(g => g.CoversProject(project)).ToList();

        var (reason, hint) = forProject switch
        {
            _ when forProject.Any(g => g.Status == AgentGrantStatus.Proposed) =>
                ("pending-approval",
                    $"A {needed} grant is proposed but not approved yet. Ask a tenant Owner or Admin to approve it."),
            _ when forProject.Any(g => g.Status == AgentGrantStatus.Approved && g.ExpiresAt is not null && g.ExpiresAt <= now) =>
                ("expired",
                    $"Your {needed} grant has expired. Ask a tenant Owner or Admin to grant it again."),
            _ when forProject.Any(g => g.Status == AgentGrantStatus.Revoked) =>
                ("revoked",
                    $"Your {needed} grant was revoked. Ask a tenant Owner or Admin to propose and approve a new one."),
            _ when forTool.Count > 0 =>
                ("other-project",
                    $"You hold {needed} on a different project only. Ask a tenant Owner or Admin to grant it for this project."),
            _ => ("not-granted",
                    $"Ask a tenant Owner or Admin to grant and approve {needed} for this project."),
        };

        var active = all
            .Where(g => g.IsActive(now) && g.CoversProject(project))
            .Select(g => g.Capability.ToString())
            .Distinct()
            .OrderBy(c => c, StringComparer.Ordinal)
            .ToList();

        return new McpMissingGrantException(
            $"{subject} requires an active {needed} grant for this project. {hint}",
            reason,
            required.Select(c => c.ToString()).ToList(),
            active,
            hint);
    }

    public static async Task<HashSet<AgentCapability>> LoadActiveCapabilitiesAsync(
        IAgentGrantRepository grants,
        TenantId tenant,
        ProjectId project,
        PrincipalId agent,
        CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        return (await grants.ListForAgentAsync(tenant, agent, ct))
            .Where(g => g.IsActive(now) && g.CoversProject(project))
            .Select(g => g.Capability)
            .ToHashSet();
    }

    public static bool IsAllowed(string toolName, IReadOnlySet<AgentCapability> capabilities) =>
        TryGetRequiredCapabilities(toolName, out var required) && required.Any(capabilities.Contains);
}
