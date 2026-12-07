import { useEffect, useMemo, useState, type FormEvent } from 'react';
import { apiFetch } from '../../lib/api';
import { useTemplates } from '../../lib/catalogue';
import { knowledgeKind } from '../../lib/knowledgeKind';
import type { Milestone, WorkItem } from '../../lib/types';
import { useWorkspace } from '../../workspace/WorkspaceContext';
import { DesignChangeGate } from '../DesignChangeGate';
import { ItemPicker } from '../ItemPicker';

/** Adding work and milestones by hand. Agents normally do this with the plan, so it stays behind a switch. */
export function WorkPlanForms({ onCreated }: { onCreated: (id: string) => void }) {
  return (
    <div className="space-y-3">
      <DesignChangeGate title="Add work yourself" summary="Agents break the design into work. Open this only to add something you decide on.">
        <WorkForm onCreated={onCreated} />
      </DesignChangeGate>
      <DesignChangeGate title="Add a milestone yourself" summary="A milestone groups work that is delivered together, such as a first release.">
        <MilestoneForm />
      </DesignChangeGate>
    </div>
  );
}

export function WorkForm({ onCreated, initialMilestoneId = '' }: { onCreated: (id: string) => void; initialMilestoneId?: string }) {
  const { tenantId, project, live, busy, run, milestones, workItems, knowledge, outline, refresh } = useWorkspace();
  const templates = useTemplates();
  const [form, setForm] = useState({ key: '', title: '', description: '' });
  const [milestoneId, setMilestoneId] = useState(initialMilestoneId);
  useEffect(() => setMilestoneId(initialMilestoneId), [initialMilestoneId]);
  const [dependencyId, setDependencyId] = useState('');
  const [basisId, setBasisId] = useState('');
  // Only a reviewed item that is part of the outline can back work: the same rule the link to its revision enforces.
  const basisItems = useMemo(
    () =>
      knowledge
        .filter((item) => item.currentRevisionId && item.reviewState === 'Reviewed' && outline.nodes.some((node) => node.itemId === item.id))
        .map((item) => ({ id: item.id, label: `${item.key} · ${knowledgeKind(item.typeId, templates).category} · ${item.title}` })),
    [knowledge, outline.nodes, templates],
  );
  const basis = knowledge.find((item) => item.id === basisId);

  // Picking an item fills what is still empty, so nobody retypes the approved wording.
  function chooseBasis(id: string) {
    setBasisId(id);
    const item = knowledge.find((entry) => entry.id === id);
    if (!item) return;
    setForm((current) => ({
      key: current.key || `${item.key}-WORK`,
      title: current.title || `Build: ${item.title}`,
      description: current.description || item.description?.trim() || `Deliver ${item.key} · ${item.title} as approved, and show that its checks pass.`,
    }));
  }

  async function create(event: FormEvent) {
    event.preventDefault();
    if (!tenantId || !project) return;
    const base = `/tenants/${tenantId}/projects/${project.id}`;
    const created = await run(() =>
      apiFetch<WorkItem>(`${base}/work-items`, {
        method: 'POST',
        body: JSON.stringify({
          ...form,
          milestoneId: milestones.some((item) => item.id === milestoneId) ? milestoneId : null,
          ownerId: null,
          dueAt: null,
          priority: 'Normal',
          dependsOn: workItems.some((item) => item.id === dependencyId) ? [dependencyId] : [],
        }),
      }),
    );
    if (!created) return;
    // Link it to the approved revision, so a later change to the design is noticed here.
    if (basis?.currentRevisionId) {
      await run(() =>
        apiFetch(`${base}/plan/work-links`, {
          method: 'POST',
          body: JSON.stringify({ workItemId: created.id, knowledgeItemId: basis.id, revisionId: basis.currentRevisionId }),
        }),
      );
    }
    setForm({ key: '', title: '', description: '' });
    setDependencyId('');
    setBasisId('');
    await refresh();
    onCreated(created.id);
  }

  return (
    <form onSubmit={create} className="space-y-3 p-5">
      <ItemPicker
        label="What should it deliver? (an approved design item)"
        items={basisItems}
        value={basisId}
        onChange={chooseBasis}
        emptyLabel="Nothing from the design"
        placeholder="Search by key or title"
        disabled={!live}
      />
      <label className="block space-y-1 text-xs font-semibold">
        <span>Short name</span>
        <input required className="field" placeholder="Build placing an order" value={form.title} onChange={(event) => setForm({ ...form, title: event.target.value })} />
      </label>
      <label className="block space-y-1 text-xs font-semibold">
        <span>What exactly is delivered, and how is it checked?</span>
        <textarea required className="field min-h-24" value={form.description} onChange={(event) => setForm({ ...form, description: event.target.value })} />
      </label>
      <label className="block space-y-1 text-xs font-semibold">
        <span>Key <span className="font-normal text-[var(--muted)]">(a short code to refer to it by)</span></span>
        <input required className="field" placeholder="W-04" value={form.key} onChange={(event) => setForm({ ...form, key: event.target.value })} />
      </label>
      <label className="block space-y-1 text-xs font-semibold">
        <span>Milestone <span className="font-normal text-[var(--muted)]">(optional)</span></span>
        <select className="field" value={milestones.some((item) => item.id === milestoneId) ? milestoneId : ''} onChange={(event) => setMilestoneId(event.target.value)}>
          <option value="">None</option>
          {milestones.map((item) => <option key={item.id} value={item.id}>{item.title}</option>)}
        </select>
      </label>
      <label className="block space-y-1 text-xs font-semibold">
        <span>Has to wait for <span className="font-normal text-[var(--muted)]">(optional)</span></span>
        <select className="field" value={workItems.some((item) => item.id === dependencyId) ? dependencyId : ''} onChange={(event) => setDependencyId(event.target.value)}>
          <option value="">Nothing</option>
          {workItems.map((item) => <option key={item.id} value={item.id}>{item.key} · {item.title}</option>)}
        </select>
      </label>
      <button className="btn btn-primary" disabled={!live || busy}>Add this work</button>
    </form>
  );
}

export function MilestoneForm({ onCreated }: { onCreated?: (milestone: Milestone) => void }) {
  const { tenantId, project, live, busy, run, setMilestones } = useWorkspace();
  const [form, setForm] = useState({ key: '', title: '' });

  async function create(event: FormEvent) {
    event.preventDefault();
    if (!tenantId || !project) return;
    const created = await run(() =>
      apiFetch<Milestone>(`/tenants/${tenantId}/projects/${project.id}/milestones`, { method: 'POST', body: JSON.stringify({ ...form, dueAt: null }) }),
    );
    if (!created) return;
    setMilestones((current) => [created, ...current]);
    setForm({ key: '', title: '' });
    onCreated?.(created);
  }

  return (
    <form onSubmit={create} className="space-y-3 p-5">
      <label className="block space-y-1 text-xs font-semibold">
        <span>What is delivered?</span>
        <input required className="field" placeholder="First release customers can use" value={form.title} onChange={(event) => setForm({ ...form, title: event.target.value })} />
      </label>
      <label className="block space-y-1 text-xs font-semibold">
        <span>Key <span className="font-normal text-[var(--muted)]">(a short code to refer to it by)</span></span>
        <input required className="field" placeholder="M1" value={form.key} onChange={(event) => setForm({ ...form, key: event.target.value })} />
      </label>
      <button className="btn btn-primary" disabled={!live || busy}>Add this milestone</button>
    </form>
  );
}
