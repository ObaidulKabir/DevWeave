import { FormEvent, useMemo, useState } from 'react';
import { Link } from 'react-router-dom';
import { AgentBundle } from '../components/AgentBundle';
import { AgentPushCallout } from '../components/AgentPushCallout';
import { ConfirmDialog } from '../components/ConfirmDialog';
import { DesignChangeGate } from '../components/DesignChangeGate';
import { ItemPicker } from '../components/ItemPicker';
import { EmptyState, Panel, Row } from '../components/Panel';
import { WorkProposalsPanel } from '../components/WorkProposalsPanel';
import { StateBadge } from '../components/StateBadge';
import { MetaLine } from '../components/MetaLine';
import { apiFetch } from '../lib/api';
import { channelMessageCount } from '../lib/coordination';
import { shortId } from '../lib/format';
import type { Milestone, WorkClaim, WorkItem } from '../lib/types';
import { useWorkspace } from '../workspace/WorkspaceContext';

/** One plain sentence for a claim: who has it, what they promised, and what happens next. */
function claimSummary(claim?: WorkClaim): string {
  if (!claim || claim.state === 'None') return 'Not claimed';
  const by = claim.expectedFinishBy ? new Date(claim.expectedFinishBy).toLocaleString() : null;
  const holder = claim.holderId ? `Held by ${shortId(claim.holderId)}` : 'Held';
  const promise = by ? `, promised to finish by ${by}` : '';
  switch (claim.state) {
    case 'Held':
      return `${holder}${promise}.`;
    case 'Overdue':
      return `${holder}${promise}; ${claim.overdueMinutes ?? 0} min past that. Another agent takes it over if it runs further over.`;
    case 'Stale':
      return `${holder}${promise}; ${claim.overdueMinutes ?? claim.idleMinutes ?? 0} min past. The next agent that asks for work takes it over.`;
    default:
      return `${holder}${promise}. No progress for too long${claim.reclaimCount > 0 ? ` after ${claim.reclaimCount} takeover(s)` : ''}: release it to the pool or decide what to do.`;
  }
}

export function WorkPage() {
  const {
    tenantId, project, live, busy, run, milestones, workItems, setMilestones, setWorkItems, channels, knowledge, outline, refresh,
  } = useWorkspace();
  const postedMessages = useMemo(() => channelMessageCount(channels), [channels]);
  const [milestoneForm, setMilestoneForm] = useState({ key: '', title: '' });
  const [workForm, setWorkForm] = useState({ key: '', title: '', description: '' });
  const [milestoneId, setMilestoneId] = useState('');
  const [dependencyId, setDependencyId] = useState('');
  const [basisId, setBasisId] = useState('');
  // Only a reviewed item that is part of the outline can back work: the same rule the revision-pinned link enforces.
  const basisItems = useMemo(
    () => knowledge
      .filter((item) => item.currentRevisionId && item.reviewState === 'Reviewed' && outline.nodes.some((node) => node.itemId === item.id))
      .map((item) => ({ id: item.id, label: `${item.key} · ${item.title}` })),
    [knowledge, outline.nodes],
  );
  const basis = knowledge.find((item) => item.id === basisId);

  // Picking an item fills what is still empty, so the reviewer starts from the approved wording instead of retyping it.
  function chooseBasis(id: string) {
    setBasisId(id);
    const item = knowledge.find((entry) => entry.id === id);
    if (!item) return;
    setWorkForm((form) => ({
      key: form.key || `${item.key}-WORK`,
      title: form.title || `Implement ${item.title}`,
      description: form.description
        || [
          `Delivers ${item.key} · ${item.title} (revision ${item.currentRevisionNumber}).`,
          item.description?.trim() || null,
          'Acceptance: the reviewed revision is met and its checks pass.',
        ].filter(Boolean).join(String.fromCharCode(10, 10)),
    }));
  }
  const [reportTarget, setReportTarget] = useState<WorkItem | null>(null);
  const [releaseTarget, setReleaseTarget] = useState<WorkItem | null>(null);

  async function createMilestone(event: FormEvent) {
    event.preventDefault();
    if (!tenantId || !project) return;
    const created = await run(() =>
      apiFetch<Milestone>(`/tenants/${tenantId}/projects/${project.id}/milestones`, {
        method: 'POST',
        body: JSON.stringify({ key: milestoneForm.key, title: milestoneForm.title, dueAt: null }),
      }),
    );
    if (created) {
      setMilestones((current) => [created, ...current]);
      setMilestoneForm({ key: '', title: '' });
    }
  }

  async function createWork(event: FormEvent) {
    event.preventDefault();
    if (!tenantId || !project) return;
    const created = await run(() =>
      apiFetch<WorkItem>(`/tenants/${tenantId}/projects/${project.id}/work-items`, {
        method: 'POST',
        body: JSON.stringify({
          key: workForm.key,
          title: workForm.title,
          description: workForm.description,
          milestoneId: milestones.some((item) => item.id === milestoneId) ? milestoneId : null,
          ownerId: null,
          dueAt: null,
          priority: 'Normal',
          dependsOn: workItems.some((item) => item.id === dependencyId) ? [dependencyId] : [],
        }),
      }),
    );
    if (created) {
      setWorkItems((current) => [created, ...current]);
      setWorkForm({ key: '', title: '', description: '' });
      setDependencyId('');
      // Record the enforced, revision-pinned link, so a later change to the requirement flags this work for review.
      if (basis?.currentRevisionId) {
        const linked = await run(() =>
          apiFetch(`/tenants/${tenantId}/projects/${project.id}/plan/work-links`, {
            method: 'POST',
            body: JSON.stringify({ workItemId: created.id, knowledgeItemId: basis.id, revisionId: basis.currentRevisionId }),
          }),
        );
        if (linked) await refresh();
      }
      setBasisId('');
    }
  }

  async function releaseClaim() {
    if (!tenantId || !project || !releaseTarget) return;
    const target = releaseTarget;
    const result = await run(() =>
      apiFetch<{ item: WorkItem }>(`/tenants/${tenantId}/projects/${project.id}/work-items/${target.id}/release`, {
        method: 'POST',
        body: JSON.stringify({
          reason: `Released from Owner Studio (${claimSummary(target.claim)})`,
          expectedVersion: target.version ?? 1,
        }),
      }),
    );
    setReleaseTarget(null);
    if (result?.item) {
      setWorkItems((current) => current.map((item) => (item.id === result.item.id ? result.item : item)));
    }
  }

  async function reportComplete() {
    if (!tenantId || !project || !reportTarget) return;
    const updated = await run(() =>
      apiFetch<WorkItem>(`/tenants/${tenantId}/projects/${project.id}/work-items/${reportTarget.id}/report`, {
        method: 'POST',
        body: JSON.stringify({
          state: 'Completed',
          reason: 'Reported complete from Owner Studio',
          expectedVersion: reportTarget.version ?? 1,
        }),
      }),
    );
    setReportTarget(null);
    if (updated) {
      setWorkItems((current) => current.map((item) => (item.id === updated.id ? updated : item)));
    }
  }

  return (
    <div className="space-y-6">
      <section className="panel rounded-2xl p-5" aria-labelledby="work-explainer-title">
        <p className="text-[11px] font-semibold uppercase tracking-[0.18em] text-[var(--signal)]">03 / Deliver the plan</p>
        <h2 id="work-explainer-title" className="font-display mt-2 text-xl font-bold">Work turns reviewed intent into deliverables</h2>
        <p className="mt-2 max-w-3xl text-sm leading-relaxed text-[var(--muted)]">
          A milestone groups a delivery outcome; a work item describes one executable result. Record its supporting
          knowledge keys and revisions in the description so reviewers can trace why it exists. A dependency here
          connects work items, not knowledge items.
        </p>
        <p className="mt-3 text-xs leading-relaxed text-[var(--muted)]">
          Example: W-01 "Implement create-task API" is derived from K-02 at a specific revision; W-02 depends on W-01
          and cites K-03 plus K-04. Reporting complete is only a claim; verification and approval remain separate.
          Coordination WorkPackages used by agent runtimes are a different record.
        </p>
        <Link to="/knowledge" className="mt-4 inline-flex text-sm font-semibold text-[var(--signal)] hover:underline">
          Check supporting knowledge →
        </Link>
      </section>
      <AgentPushCallout pendingPlanImports={0} channelMessageCount={postedMessages} />
      <WorkProposalsPanel />
      <div className="grid gap-6 xl:grid-cols-2">
      <Panel title="Milestones" subtitle="Group work around a meaningful delivery outcome, such as an MVP release.">
        {milestones.length === 0 ? <EmptyState label="No milestones yet." /> : (
          <div className="divide-y divide-[var(--line)]">
            {milestones.map((milestone) => (
              <Row
                key={milestone.id}
                title={milestone.title}
                subtitle={milestone.key}
                meta={<StateBadge value={milestone.state} />}
              />
            ))}
          </div>
        )}
<DesignChangeGate title="Change the design yourself: add a milestone" summary="Agents plan the milestones and push them with the plan. Open this only to add one you decide on.">
        <form onSubmit={createMilestone} className="space-y-3 border-t border-[var(--line)] p-5">
          <h3 className="text-sm font-semibold">Create a milestone</h3>
          <label className="block space-y-1 text-xs font-semibold" htmlFor="milestone-key">
            <span>Milestone key</span>
            <input id="milestone-key" required className="field" placeholder="M1-MVP" value={milestoneForm.key} onChange={(e) => setMilestoneForm({ ...milestoneForm, key: e.target.value })} />
          </label>
          <label className="block space-y-1 text-xs font-semibold" htmlFor="milestone-title">
            <span>Delivery outcome</span>
            <input id="milestone-title" required className="field" placeholder="First usable task board" value={milestoneForm.title} onChange={(e) => setMilestoneForm({ ...milestoneForm, title: e.target.value })} />
          </label>
          <button className="btn btn-primary" disabled={!live || busy}>Create milestone</button>
        </form>
</DesignChangeGate>
      </Panel>

      <Panel title="Work board" subtitle="Each badge describes a different question: planned, reported, verified and approved.">
        {workItems.length === 0 ? <EmptyState label="No work items yet." /> : (
          <div className="divide-y divide-[var(--line)]">
            {workItems.map((item) => (
              <div key={item.id} className="px-5 py-4">
                <div className="flex flex-wrap items-start justify-between gap-3">
                  <div>
                    <p className="text-sm font-semibold">{item.title}</p>
                    <p className="mt-1 text-xs text-[var(--muted)]">{item.key}</p>
                    {item.description ? <p className="mt-2 text-xs leading-relaxed text-[var(--muted)]">{item.description}</p> : null}
                  </div>
                  <button className="btn btn-ghost" disabled={!live || busy} onClick={() => setReportTarget(item)}>
                    Report complete
                  </button>
                </div>
                <div className="mt-3 flex flex-wrap gap-2">
                  <StateBadge label="plan" value={item.plannedState} />
                  <StateBadge label="report" value={item.reportedState} />
                  <StateBadge label="verify" value={item.verificationState} />
                  <StateBadge label="approve" value={item.approvalState} />
                </div>
                {item.claim && item.claim.state !== 'None' ? (
                  <div className="mt-3 flex flex-wrap items-center gap-2 rounded-lg border border-[var(--line)] bg-[var(--mist)]/40 px-3 py-2 text-xs">
                    <StateBadge label="claim" value={item.claim.state} />
                    <span className="min-w-0 flex-1 text-[var(--ink-soft)]">{claimSummary(item.claim)}</span>
                    <button
                      type="button"
                      className="btn btn-ghost px-2 py-1 text-xs"
                      disabled={!live || busy}
                      onClick={() => setReleaseTarget(item)}
                    >
                      Release to pool
                    </button>
                  </div>
                ) : null}
                <AgentBundle workItemId={item.id} />
                <MetaLine revision={item.version} updatedAt={item.updatedAt} verification={item.verificationState} />
              </div>
            ))}
          </div>
        )}
<DesignChangeGate title="Change the design yourself: add a work item" summary="Agents break the requirements into work and push it with the plan. Open this only to add an item you decide on.">
        <form onSubmit={createWork} className="space-y-3 border-t border-[var(--line)] p-5">
          <h3 className="text-sm font-semibold">Create a work item</h3>
          <ItemPicker
            label="Start from a reviewed Knowledge item (optional)"
            items={basisItems}
            value={basisId}
            onChange={chooseBasis}
            emptyLabel="Not based on Knowledge"
            placeholder="Search by key or title"
            disabled={!live}
          />
          {basis ? (
            <p className="text-xs text-[var(--muted)]">
              The work will be linked to {basis.key} revision {basis.currentRevisionNumber}. If that requirement changes later, this work is flagged for review.
            </p>
          ) : null}
          <label className="block space-y-1 text-xs font-semibold" htmlFor="work-key">
            <span>Work key</span>
            <input id="work-key" required className="field" placeholder="TB-01" value={workForm.key} onChange={(e) => setWorkForm({ ...workForm, key: e.target.value })} />
          </label>
          <label className="block space-y-1 text-xs font-semibold" htmlFor="work-title">
            <span>Deliverable</span>
            <input id="work-title" required className="field" placeholder="Implement create-task API" value={workForm.title} onChange={(e) => setWorkForm({ ...workForm, title: e.target.value })} />
          </label>
          <label className="block space-y-1 text-xs font-semibold" htmlFor="work-description">
            <span>Description and acceptance checks</span>
            <textarea id="work-description" required className="field min-h-24" placeholder="What is delivered? Which knowledge keys/revisions justify it? How will it be tested?" value={workForm.description} onChange={(e) => setWorkForm({ ...workForm, description: e.target.value })} />
          </label>
          <label className="block space-y-1 text-xs font-semibold" htmlFor="work-milestone">
            <span>Milestone <span className="font-normal text-[var(--muted)]">(optional)</span></span>
            <select id="work-milestone" className="field" value={milestones.some((item) => item.id === milestoneId) ? milestoneId : ''} onChange={(e) => setMilestoneId(e.target.value)}>
              <option value="">No milestone</option>
              {milestones.map((item) => <option key={item.id} value={item.id}>{item.key} - {item.title}</option>)}
            </select>
          </label>
          <label className="block space-y-1 text-xs font-semibold" htmlFor="work-dependency">
            <span>Depends on another work item <span className="font-normal text-[var(--muted)]">(optional)</span></span>
            <select id="work-dependency" className="field" value={workItems.some((item) => item.id === dependencyId) ? dependencyId : ''} onChange={(e) => setDependencyId(e.target.value)}>
              <option value="">No dependency</option>
              {workItems.map((item) => <option key={item.id} value={item.id}>{item.key} - {item.title}</option>)}
            </select>
          </label>
          <p className="text-xs leading-relaxed text-[var(--muted)]">
            {basis
              ? 'The link to the chosen Knowledge revision is recorded when you create the item.'
              : 'Without a Knowledge item above, the description is the only record of why this work exists.'}
            {' '}Additional dependency and state actions are available through the work-planning API.
          </p>
          <button className="btn btn-primary" disabled={!live || busy}>Create work item</button>
        </form>
</DesignChangeGate>
      </Panel>
      </div>

      <ConfirmDialog
        open={Boolean(releaseTarget)}
        title="Release this work to the pool?"
        body={
          <>
            The agent working on <strong>{releaseTarget?.key}</strong> loses the claim, the item goes back to
            NotStarted, and any agent can take it. Use this when the agent has stopped making progress.
          </>
        }
        confirmLabel="Release to pool"
        danger
        busy={busy}
        onCancel={() => setReleaseTarget(null)}
        onConfirm={releaseClaim}
      />

      <ConfirmDialog
        open={Boolean(reportTarget)}
        title="Report work complete?"
        body="Reporting execution is distinct from verification and approval. This writes an audited state transition (UI-06)."
        confirmLabel="Report complete"
        busy={busy}
        onCancel={() => setReportTarget(null)}
        onConfirm={reportComplete}
      />
    </div>
  );
}
