using DevWeave.Domain.Coordination;
using DevWeave.Domain.Identity;
using DevWeave.Domain.Lifecycle;
using DevWeave.Domain.Planning;
using DevWeave.Domain.Projects;
using DevWeave.Domain.Relations;

namespace DevWeave.Domain.Tests.Planning;

public sealed class UnaffectedWorkSelectionTests
{
    [Fact]
    public void One_changed_revision_continues_only_work_outside_its_closure()
    {
        var tenant = TenantId.New();
        var project = ProjectId.New();
        var actor = PrincipalId.New();
        var oldBaseline = Guid.NewGuid();
        var newBaseline = Guid.NewGuid();
        var changedItem = Guid.NewGuid();
        var neighborItem = Guid.NewGuid();
        var untouchedItem = Guid.NewGuid();
        var oldRevision = Guid.NewGuid();
        var neighborRevision = Guid.NewGuid();
        var untouchedRevision = Guid.NewGuid();
        var changedWork = WorkItemId.New();
        var waitingWork = WorkItemId.New();
        var freeWork = WorkItemId.New();

        var campaign = ExecutionCampaign.Create(tenant, project, oldBaseline, "build", "Mediated");
        var changed = WorkPackage.Create(
            tenant, project, campaign.Id, oldBaseline, "changed", "implements the new text",
            [oldRevision], [changedWork.Value]);
        var neighbor = WorkPackage.Create(
            tenant, project, campaign.Id, oldBaseline, "neighbor", "depends on the changed item",
            [neighborRevision], [waitingWork.Value]);
        var waiting = WorkPackage.Create(
            tenant, project, campaign.Id, oldBaseline, "waiting", "waits for the changed work",
            [untouchedRevision], [waitingWork.Value]);
        var free = WorkPackage.Create(
            tenant, project, campaign.Id, oldBaseline, "free", "unrelated deliverable",
            [untouchedRevision], [freeWork.Value]);
        var unscoped = WorkPackage.Create(tenant, project, campaign.Id, oldBaseline, "unscoped", "no scope");

        var revisionItems = new Dictionary<Guid, Guid>
        {
            [oldRevision] = changedItem,
            [neighborRevision] = neighborItem,
            [untouchedRevision] = untouchedItem,
        };
        var closure = UnaffectedWorkSelection.ItemClosure(
            new HashSet<Guid> { changedItem },
            [(changedItem, neighborItem, RelationTypeCodes.DependsOn, true)]);
        var current = new HashSet<Guid> { Guid.NewGuid(), neighborRevision, untouchedRevision };

        var open = new List<WorkPackage> { changed, neighbor, waiting, free, unscoped };
        var survivors = open
            .Where(package => UnaffectedWorkSelection.ScopeSurvives(package, newBaseline, current, closure, revisionItems))
            .ToList();
        var stopped = open.Except(survivors).ToList();
        var dependencies = new List<WorkItemDependency>
        {
            WorkItemDependency.Create(tenant, project, waitingWork, changedWork, actor),
        };
        survivors = UnaffectedWorkSelection.WithoutWorkWaitingOn(survivors, stopped, dependencies);

        Assert.Equal(["free"], survivors.Select(package => package.Key).ToArray());
        Assert.Contains(neighborItem, closure);
    }
}
