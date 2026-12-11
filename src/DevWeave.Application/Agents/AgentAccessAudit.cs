using System.Text.Json;
using DevWeave.Application.Abstractions;
using DevWeave.Domain.Agents;
using DevWeave.Domain.Audit;
using DevWeave.Domain.Identity;

namespace DevWeave.Application.Agents;

/// <summary>
/// Who gave an agent a key or a permission, or took one away (rule 14 of docs/control-plane-rules.md). The record is saved
/// together with the change. It never holds the key itself.
/// </summary>
internal static class AgentAccessAudit
{
    public static Task KeyAsync(IAuditRepository? audit, AgentCredential credential, PrincipalId? actor, string action, CancellationToken ct) =>
        audit is null || actor is null
            ? Task.CompletedTask
            : audit.AddAsync(AuditRecord.Record(credential.TenantId, actor, action, "AgentCredential", credential.Id.Value.ToString(),
                JsonSerializer.Serialize(new { agentId = credential.AgentId.Value, subject = credential.Label, expiresAt = credential.ExpiresAt })), ct);

    public static async Task PermissionAsync(
        IAuditRepository? audit, IPrincipalRepository principals, AgentGrant grant, PrincipalId? actor, string action, CancellationToken ct)
    {
        if (audit is null || actor is null)
            return;
        var agent = await principals.GetByIdAsync(grant.TenantId, grant.AgentId, ct);
        await audit.AddAsync(AuditRecord.Record(grant.TenantId, actor, action, "AgentGrant", grant.Id.Value.ToString(),
            JsonSerializer.Serialize(new
            {
                projectId = grant.ProjectId?.Value,
                agentId = grant.AgentId.Value,
                subject = agent?.Alias ?? agent?.Email,
                reason = grant.Capability.ToString(),
            })), ct);
    }
}
