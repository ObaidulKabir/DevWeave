using System.Text;
using System.Text.Json;
using DevWeave.Application.Abstractions;
using DevWeave.Application.Lifecycle;
using DevWeave.Domain.Audit;
using DevWeave.Domain.Identity;
using DevWeave.Domain.Projects;
using DevWeave.Domain.SourceControl;

namespace DevWeave.Application.SourceControl;

/// <summary>
/// The rules a project's Owners and Admins set for how agents use GitHub (ADR-003). Every member of the project can read them and
/// their history. Each change is a new version with a reason, and is in the audit log.
/// </summary>
public sealed class SourceControlRules(
    ISourceControlPolicyRepository policies,
    ISourceControlRepository sourceControl,
    IPrincipalRepository principals,
    IProjectMembershipRepository memberships,
    IMembershipRepository tenantMemberships,
    IContentInspector inspector,
    IAuditRepository audit,
    IUnitOfWork unitOfWork)
{
    public const int MaxHistory = 50;

    /// <summary>The newest version first. Empty when nobody ever set a rule.</summary>
    public async Task<IReadOnlyList<SourceControlPolicy>> HistoryAsync(TenantId tenantId, ProjectId projectId, PrincipalId actor, CancellationToken ct = default)
    {
        await ProjectWorkAuthorization.EnsureCanReadAsync(principals, memberships, tenantId, projectId, actor, ct, tenantMemberships);
        return await policies.ListAsync(tenantId, projectId, MaxHistory, ct);
    }

    /// <summary>
    /// Each control with the modes this project can choose now. The one it has stays in the list, also when something it needs has
    /// gone since.
    /// </summary>
    public async Task<IReadOnlyList<AgentControlInfo>> OfferedAsync(TenantId tenantId, ProjectId projectId, SourceControlPolicy? current, CancellationToken ct = default)
    {
        var connections = await sourceControl.ListConnectionsAsync(tenantId, projectId, ct);
        return AgentControls.All.Select(info => AgentControls.MissingFor(info.Control, connections) is not { } missing ? info : info with
        {
            Modes = info.Modes.Where(mode => mode == ControlMode.Off || mode == current?.ModeOf(info.Control)).ToArray(),
            Needs = missing,
        }).ToArray();
    }

    /// <summary>The rules in force, or null when every control is off. For callers that already checked who asks.</summary>
    public Task<SourceControlPolicy?> CurrentAsync(TenantId tenantId, ProjectId projectId, CancellationToken ct = default) =>
        policies.GetCurrentAsync(tenantId, projectId, ct);

    /// <summary>
    /// What the project does with a repository pointer an agent adds. Null when <paramref name="adder"/> is not an agent: the rule
    /// is not about people.
    /// </summary>
    public async Task<ControlMode?> ForPointerOfAsync(TenantId tenantId, ProjectId projectId, PrincipalId adder, CancellationToken ct = default) =>
        (await principals.GetByIdAsync(tenantId, adder, ct))?.Type == PrincipalType.AiAgent
            ? (await policies.GetCurrentAsync(tenantId, projectId, ct))?.ModeOf(AgentControl.AgentPointers) ?? ControlMode.Off
            : null;

    /// <param name="expectedVersion">The version the person was looking at, 0 when there was none. Another one means somebody else was faster.</param>
    public async Task<SourceControlPolicy> ChangeAsync(TenantId tenantId, ProjectId projectId, PrincipalId actor, int expectedVersion,
        IReadOnlyDictionary<AgentControl, ControlMode> changes, string reason, CancellationToken ct = default)
    {
        await ProjectWorkAuthorization.EnsureMemberAsync(memberships, tenantId, projectId, actor, reviewerOnly: true, ct, tenantMemberships);
        var previous = await policies.GetCurrentAsync(tenantId, projectId, ct);
        var offered = await OfferedAsync(tenantId, projectId, previous, ct);
        foreach (var (control, mode) in changes)
        {
            var info = offered.Single(known => known.Control == control);
            if (!info.Modes.Contains(mode))
                throw new ArgumentException($"\"{info.Name}\" cannot be set to {mode}. {info.Needs}".TrimEnd());
        }
        if ((previous?.Version ?? 0) != expectedVersion)
            throw new ConflictException("Somebody else changed the rules in the meantime. Look at them again before you change them.");
        if (changes.All(change => (previous?.ModeOf(change.Key) ?? ControlMode.Off) == change.Value))
            throw new ArgumentException("Nothing would change.");

        var next = SourceControlPolicy.Next(tenantId, projectId, previous, changes, actor, reason);
        // The same content policy as every other text that comes in: no secrets and no source code.
        var inspection = await inspector.InspectAsync(string.Empty, "text/plain", Encoding.UTF8.GetBytes(next.Reason), ct);
        if (inspection.Verdict != ContentVerdict.Allow)
            throw new ArgumentException($"The content policy does not allow this reason. {string.Join(" ", inspection.Reasons)}");

        policies.Add(next);
        await audit.AddAsync(AuditRecord.Record(tenantId, actor, "project.source_control_rules.changed", "Project", projectId.Value.ToString(),
            JsonSerializer.Serialize(new
            {
                version = next.Version,
                reason = next.Reason,
                changes = changes.ToDictionary(change => change.Key.ToString(), change => new
                {
                    from = (previous?.ModeOf(change.Key) ?? ControlMode.Off).ToString(),
                    to = change.Value.ToString(),
                }),
            })), ct);
        await unitOfWork.SaveChangesAsync(ct);
        return next;
    }
}
