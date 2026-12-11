using System.Text.Json;
using DevWeave.Application.Abstractions;
using DevWeave.Application.Security;
using DevWeave.Domain.Audit;
using DevWeave.Domain.Identity;
using DevWeave.Domain.Knowledge;
using DevWeave.Domain.Lifecycle;
using DevWeave.Domain.Projects;

namespace DevWeave.Application.Projects;

/// <summary>One thing that happened in a project: who did it, to what, and why. <see cref="Action"/> is the code it was recorded under.</summary>
public sealed record ProjectHistoryEntry(Guid Id, DateTimeOffset At, Guid ActorId, string Actor, bool ByAgent, string Action, string? Subject, string? Detail);

/// <summary>
/// What happened in a project, newest first, so that its people can follow along (rules 10 and 14 of
/// docs/control-plane-rules.md). It puts the audit log and the steps of the work together, and leaves out what is about an
/// item the reader may not see.
/// </summary>
public sealed class ProjectHistory(
    IProjectHistoryRepository history,
    IPrincipalRepository principals,
    IKnowledgeItemRepository knowledge,
    IWorkPlanningRepository work,
    IProjectMembershipRepository projectMemberships,
    IMembershipRepository tenantMemberships)
{
    public const int MaxEntries = 200;

    public async Task<IReadOnlyList<ProjectHistoryEntry>> ListAsync(TenantId tenant, ProjectId project, PrincipalId reader, int limit, CancellationToken ct = default)
    {
        limit = Math.Clamp(limit, 1, MaxEntries);
        var role = await TenantProjectAccess.ResolveProjectRoleAsync(projectMemberships, tenant, project, reader, ct, tenantMemberships);
        var ceiling = role is { } known ? ClassificationAccess.CeilingFor(known) : Classification.Internal;

        var items = new Dictionary<Guid, KnowledgeItem?>();
        var works = (await work.ListWorkItemsAsync(tenant, project, ct)).ToDictionary(item => item.Id.Value, item => $"{item.Key} {item.Title}");
        var actors = new Dictionary<Guid, Principal?>();

        var entries = new List<ProjectHistoryEntry>();
        foreach (var record in await history.ListRecordsAsync(tenant, project, limit, ct))
        {
            var said = Read(record);
            var subject = said.Subject;
            if (said.KnowledgeItem is { } itemId)
            {
                if (!items.TryGetValue(itemId, out var item))
                    items[itemId] = item = await knowledge.GetByIdAsync(tenant, new KnowledgeItemId(itemId), ct);
                if (item is null || item.ProjectId != project || item.Classification > ceiling)
                    continue;
                subject = $"{item.Key} {item.Title}";
            }
            else if (said.WorkItem is { } workId)
            {
                subject = works.GetValueOrDefault(workId);
            }

            entries.Add(await EntryAsync(record.Id.Value, record.OccurredAt, record.ActorId, record.Action, subject, said.Detail));
        }

        foreach (var step in await history.ListWorkAsync(tenant, project, limit, ct))
            entries.Add(await EntryAsync(step.Id.Value, step.RecordedAt, step.ActorId,
                $"work.{step.Dimension}.{step.ToState}".ToLowerInvariant(), works.GetValueOrDefault(step.WorkItemId.Value), step.Reason));

        return entries.OrderByDescending(entry => entry.At).Take(limit).ToArray();

        async Task<ProjectHistoryEntry> EntryAsync(Guid id, DateTimeOffset at, PrincipalId actorId, string action, string? subject, string? detail)
        {
            if (!actors.TryGetValue(actorId.Value, out var actor))
                actors[actorId.Value] = actor = await principals.GetByIdAsync(tenant, actorId, ct);
            return new(id, at, actorId.Value, actor?.Alias ?? actor?.Email ?? "Somebody who left", actor?.Type == PrincipalType.AiAgent, action, subject, detail);
        }
    }

    private sealed record Said(string? Subject, string? Detail, Guid? KnowledgeItem, Guid? WorkItem);

    /// <summary>Records written before they had a subject say what they are about in other words.</summary>
    private static Said Read(AuditRecord record)
    {
        if (record.MetadataJson is null)
            return new(null, null, null, null);
        using var document = JsonDocument.Parse(record.MetadataJson);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
            return new(null, null, null, null);

        string? Text(string name) =>
            root.TryGetProperty(name, out var value) && value.ValueKind is JsonValueKind.String or JsonValueKind.Number && value.ToString() is { Length: > 0 } text ? text : null;
        Guid? Id(string name) => Guid.TryParse(Text(name), out var id) ? id : null;
        Guid? Own() => Guid.TryParse(record.ResourceId, out var id) ? id : null;

        var detail = Text("reason") ?? Text("comment") ?? Text("blockedReason") ?? Text("outcome");
        return record.ResourceType switch
        {
            "KnowledgeItem" => new(null, detail, Own(), null),
            "PlanOutlineNode" => new(null, detail, Id("itemId"), null),
            "WorkItem" => new(null, detail, null, Own()),
            "PlanWorkLink" => new(null, detail, null, Id("workItemId")),
            "PlanBaseline" => new((Text("version") ?? Text("planVersion")) is { } version ? $"Version {version}" : null, Text("goal"), null, null),
            "CodebaseTarget" or "Project" => new(Text("repositoryId") ?? Text("repository") ?? Text("subject"), detail, null, null),
            _ => new(Text("subject"), Text("kind") is { } kind && record.Action == "work.stopped.decided" ? $"{kind}: {detail}" : detail, null, null),
        };
    }
}
