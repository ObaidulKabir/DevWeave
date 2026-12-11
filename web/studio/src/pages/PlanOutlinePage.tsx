import { FormEvent, ReactNode, useEffect, useState } from 'react';
import { Link } from 'react-router-dom';
import { ContentView } from '../components/ContentView';
import { Deciders } from '../components/Deciders';
import { DesignChangeGate } from '../components/DesignChangeGate';
import { ItemPicker, type PickerItem } from '../components/ItemPicker';
import { KnowledgeKindMark } from '../components/KnowledgeKindMark';
import { StateBadge } from '../components/StateBadge';
import { apiFetch } from '../lib/api';
import { useTemplates } from '../lib/catalogue';
import type { KnowledgeRevision } from '../lib/types';
import { useActiveSchemas } from '../lib/useActiveSchemas';
import { useWorkspace } from '../workspace/WorkspaceContext';

export function PlanOutlinePage() {
  const { tenantId, project, live, knowledge, outline, outlineError, run, refresh, busy } = useWorkspace();
  const templates = useTemplates();
  const schemas = useActiveSchemas(live);
  const [itemId, setItemId] = useState('');
  const [parentId, setParentId] = useState('');
  const [proposalParent, setProposalParent] = useState('');
  const [proposalKey, setProposalKey] = useState('');
  const [proposalTitle, setProposalTitle] = useState('');
  const [proposalType, setProposalType] = useState('');
  const [rationale, setRationale] = useState('');
  const [decisionNotes, setDecisionNotes] = useState<Record<string, string>>({});
  const [message, setMessage] = useState('');
  const [moveItemId, setMoveItemId] = useState('');
  const [moveParentId, setMoveParentId] = useState('');
  const [detachItemId, setDetachItemId] = useState('');
  const base = `/tenants/${tenantId}/projects/${project?.id}/plan`;
  const byId = new Map(knowledge.map((item) => [item.id, item]));
  const children = new Map<string, typeof outline.nodes>();
  outline.nodes.forEach((node) => {
    const key = node.parentItemId ?? '';
    children.set(key, [...(children.get(key) ?? []), node]);
  });
  const ordered = (parent: string, depth: number): { id: string; depth: number }[] =>
    (children.get(parent) ?? []).flatMap((node) => [{ id: node.itemId, depth }, ...ordered(node.itemId, depth + 1)]);
  const tree = ordered('', 0);
  const candidates = knowledge.filter((item) => item.currentRevisionId && !outline.nodes.some((node) => node.itemId === item.id));
  const subtreeOf = (id: string) => {
    const ids = new Set<string>([id]);
    const walk = (parent: string) => {
      (children.get(parent) ?? []).forEach((node) => {
        ids.add(node.itemId);
        walk(node.itemId);
      });
    };
    walk(id);
    return ids;
  };
  const movable = tree.filter(({ id }) => outline.nodes.some((node) => node.itemId === id && node.parentItemId));
  const moveBlocked = moveItemId ? subtreeOf(moveItemId) : new Set<string>();
  const moveParents = tree.filter(({ id }) => !moveBlocked.has(id));
  const detachable = tree.filter(({ id }) => {
    const node = outline.nodes.find((entry) => entry.itemId === id);
    return Boolean(node?.parentItemId) && !(children.get(id)?.length);
  });

  // One label per item, "KEY · Title", so a picker can be searched by either.
  const labelOf = (id: string) => {
    const item = byId.get(id);
    return item ? `${item.key} · ${item.title}` : id;
  };
  const toItems = (rows: { id: string; depth?: number }[]): PickerItem[] =>
    rows.map(({ id, depth }) => ({ id, depth, label: labelOf(id) }));
  const candidateItems = toItems(candidates.map((item) => ({ id: item.id })));
  const parentItems = toItems(tree);
  const movableItems = toItems(movable);
  const moveParentItems = toItems(moveParents);
  const detachableItems = toItems(detachable);
  // The newest active version of each type, in name order: what a proposal's typeId can validly be.
  const typeChoices = [...new Set(schemas.map((schema) => schema.namespace))].sort((a, b) => a.localeCompare(b));

  async function submit(event: FormEvent | React.MouseEvent, path: string, body: object, success: string) {
    event.preventDefault();
    if (!live) return;
    const result = await run(() => apiFetch(`${base}${path}`, { method: 'POST', body: JSON.stringify(body) }));
    if (result) {
      setMessage(success);
      await refresh();
    }
  }

  /** The item is approved first, because only an approved one can be in the plan. If adding it fails then, only that step is left. */
  async function approveAndAdd(event: FormEvent | React.MouseEvent, proposalId: string, draftId: string, revisionId: string, note: string) {
    event.preventDefault();
    if (!live) return;
    const added = await run(async () => {
      await apiFetch(`/tenants/${tenantId}/knowledge/${draftId}/approve`, { method: 'POST', body: JSON.stringify({ revisionId, comment: note || null }) });
      return apiFetch(`${base}/proposals/${proposalId}/decide`, { method: 'POST', body: JSON.stringify({ acceptedItemId: draftId, note: note || null }) });
    });
    if (added) setMessage('Approved, and part of the plan now. Agents build it once you lock the next version.');
    await refresh();
  }

  return (
    <div className="space-y-6">
      <section className="panel rounded-2xl p-5">
        <p className="text-xs font-semibold uppercase tracking-wider text-[var(--signal)]">Application decomposition</p>
        <h2 className="font-display mt-2 text-2xl font-bold">Plan outline</h2>
        <p className="mt-2 max-w-3xl text-sm text-[var(--muted)]">
          Start with one application idea, then attach revised Knowledge beneath it. You can reparent items later
          (subtree moves with them); leaf items can be detached. Semantic Relations remain separate. Agent expansions
          stay proposals until a project owner or admin reviews them.
        </p>
        {!live && <p className="mt-2 text-sm text-amber-800">Connect a live project to edit its outline.</p>}
        {outlineError && <p className="mt-2 text-sm text-rose-800" role="alert">Could not load the project outline. Check the API and your project access before editing.</p>}
        {message && <p className="mt-2 text-sm text-teal-800" role="status">{message}</p>}
      </section>

      <section className="panel rounded-2xl p-5">
        <h3 className="font-display text-lg font-bold">Knowledge hierarchy</h3>
        {!tree.length && !outlineError && <p className="mt-3 text-sm text-[var(--muted)]">No root yet. Create an application idea on the Knowledge page and add its first revision, then attach it here.</p>}
        <ol className="mt-3 space-y-2">
          {tree.map(({ id, depth }) => {
            const item = byId.get(id);
            const waiting = item?.state === 'Proposed';
            return (
              <li
                key={id}
                className={`flex flex-wrap items-center justify-between gap-2 rounded-lg border bg-white px-3 py-2 text-sm ${waiting ? 'border-amber-300' : 'border-[var(--line)]'}`}
                style={{ marginLeft: `${Math.min(depth, 8) * 20}px` }}
              >
                <span className="min-w-0">
                  <span className="font-mono text-xs text-[var(--muted)]">{item?.key ?? id}</span>{' '}
                  <span className="font-semibold">{item?.title ?? 'Knowledge item'}</span>
                  {item ? (
                    <span className="mt-1 block">
                      <KnowledgeKindMark typeId={item.typeId} templates={templates} />
                    </span>
                  ) : null}
                </span>
                <span className="flex items-center gap-2">
                  {item ? <StateBadge value={item.state} /> : null}
                  {item ? (
                    <Link to={`/knowledge?item=${item.id}`} className="text-xs font-semibold text-[var(--signal)] hover:underline">
                      {waiting ? 'Review →' : 'Open →'}
                    </Link>
                  ) : null}
                </span>
              </li>
            );
          })}
        </ol>
        {tree.length > 0 ? (
          <p className="mt-3 text-xs text-[var(--muted)]">
            {tree.filter(({ id }) => byId.get(id)?.state === 'Proposed').length} of {tree.length} outline items are waiting for review.
            All items must be approved before the plan can be locked for agents.
          </p>
        ) : null}
<DesignChangeGate title="Change the outline yourself" summary="Agents attach and arrange the outline as they design. Open this only to reshape it by hand: attach, move or detach an item.">
        <form className="mt-5 grid gap-3 sm:grid-cols-3" onSubmit={(event) => submit(event, '/outline', {
          itemId, parentItemId: parentId || null, position: outline.nodes.length,
        }, 'Knowledge attached to the outline.')}>
          <ItemPicker label="Revised Knowledge item" items={candidateItems} value={itemId} onChange={setItemId} required placeholder="Search by key or title" />
          <ItemPicker
            label="Parent"
            items={parentItems}
            value={parentId}
            onChange={setParentId}
            required={outline.nodes.length > 0}
            emptyLabel={outline.nodes.length > 0 ? undefined : 'Application root'}
            placeholder="Search by key or title"
          />
          <button className="self-end rounded-lg bg-[var(--signal)] px-4 py-2 text-sm font-semibold text-white disabled:opacity-50" disabled={!live || outlineError || busy || !candidates.length}>Attach item</button>
        </form>

        <form
          className="mt-5 grid gap-3 border-t border-[var(--line)] pt-5 sm:grid-cols-3"
          onSubmit={(event) => submit(event, '/outline/move', {
            itemId: moveItemId,
            newParentItemId: moveParentId,
            position: outline.nodes.length,
          }, 'Outline item moved.')}
        >
          <ItemPicker
            label="Move item"
            items={movableItems}
            value={moveItemId}
            onChange={(id) => { setMoveItemId(id); setMoveParentId(''); }}
            required
            placeholder="Search by key or title"
          />
          <ItemPicker label="New parent" items={moveParentItems} value={moveParentId} onChange={setMoveParentId} required placeholder="Search by key or title" />
          <button className="self-end rounded-lg border border-[var(--line)] px-4 py-2 text-sm font-semibold disabled:opacity-50" disabled={!live || outlineError || busy || !movable.length}>Move item</button>
        </form>

        <form
          className="mt-4 grid gap-3 sm:grid-cols-3"
          onSubmit={(event) => submit(event, '/outline/detach', { itemId: detachItemId }, 'Outline item detached.')}
        >
          <ItemPicker className="sm:col-span-2" label="Detach leaf" items={detachableItems} value={detachItemId} onChange={setDetachItemId} required placeholder="Search by key or title" />
          <button className="self-end rounded-lg border border-rose-200 px-4 py-2 text-sm font-semibold text-rose-800 disabled:opacity-50" disabled={!live || outlineError || busy || !detachable.length}>Detach</button>
        </form>
</DesignChangeGate>
        <Link to="/knowledge" className="mt-3 inline-block text-sm font-semibold text-[var(--signal)] hover:underline">Create or revise Knowledge</Link>
      </section>

      <section className="panel rounded-2xl p-5">
        <h3 className="font-display text-lg font-bold">Expansion proposals</h3>
        <p className="mt-1 text-xs text-[var(--muted)]">What agents want to add to the design. Read it and approve it here, and it is part of the plan.</p>
<DesignChangeGate title="Propose a child yourself" summary="Agents propose expansions as they design. Open this only to propose one of your own.">
        <form className="mt-4 grid gap-3 sm:grid-cols-2" onSubmit={(event) => submit(event, '/proposals', {
          parentItemId: proposalParent, key: proposalKey, title: proposalTitle, typeId: proposalType, rationale,
        }, 'Expansion submitted for review.')}>
          <ItemPicker label="Parent Knowledge" items={parentItems} value={proposalParent} onChange={setProposalParent} required placeholder="Search by key or title" />
          <label className="text-xs font-semibold">Suggested key<input className="field mt-1 w-full" value={proposalKey} onChange={(event) => setProposalKey(event.target.value)} maxLength={100} required /></label>
          <label className="text-xs font-semibold">Title<input className="field mt-1 w-full" value={proposalTitle} onChange={(event) => setProposalTitle(event.target.value)} maxLength={200} required /></label>
          <label className="text-xs font-semibold">Type
            {typeChoices.length > 0 ? (
              <select className="field mt-1 w-full" value={proposalType} onChange={(event) => setProposalType(event.target.value)} required>
                <option value="">Select a registered type</option>
                {typeChoices.map((type) => <option key={type} value={type}>{type}</option>)}
              </select>
            ) : (
              <input className="field mt-1 w-full" value={proposalType} onChange={(event) => setProposalType(event.target.value)} maxLength={100} required placeholder="Registered type ID, for example requirements.functional" />
            )}
          </label>
          <label className="text-xs font-semibold sm:col-span-2">Rationale<textarea className="field mt-1 w-full" value={rationale} onChange={(event) => setRationale(event.target.value)} maxLength={2000} required /></label>
          <button className="rounded-lg bg-[var(--signal)] px-4 py-2 text-sm font-semibold text-white disabled:opacity-50" disabled={!live || outlineError || busy || !tree.length}>Propose child</button>
        </form>
</DesignChangeGate>
        <ul className="mt-5 space-y-3">
          {outline.proposals.map((proposal) => {
            const matching = candidates.filter((item) => item.reviewState === 'Reviewed' && item.key === proposal.key &&
              item.title === proposal.title && item.typeId === proposal.typeId);
            // Keys are unique in a project, so there is at most one.
            const chosen = matching[0]?.id;
            // One plain sentence for why a decision button is disabled, so a grey button is never a mystery.
            const generalBlock = !live
              ? 'Connect a live project to decide proposals.'
              : outlineError
                ? 'The outline could not be loaded, so decisions are paused. Check the API and your project access.'
                : busy
                  ? 'Another change is still being saved.'
                  : null;
            // Keys are unique in a project, so the item with the proposal's key is the proposal's draft.
            const draft = knowledge.find((item) => item.key === proposal.key);
            const draftReason = (): ReactNode => {
              if (!draft) {
                return `No Knowledge item with key ${proposal.key} exists yet. Create it on the Knowledge page and get its revision reviewed first.`;
              }
              if (outline.nodes.some((node) => node.itemId === draft.id)) {
                return `${draft.key} is already part of the outline, so this proposal can only be rejected.`;
              }
              if (draft.title !== proposal.title || draft.typeId !== proposal.typeId) {
                return `${draft.key} no longer matches the proposal: it is "${draft.title}" of type ${draft.typeId}, but the proposal asks for "${proposal.title}" of type ${proposal.typeId}. Change the item back or reject this proposal and propose again.`;
              }
              if (!draft.currentRevisionId) return `${draft.key} has no revision to review yet.`;
              return (
                <>
                  <strong>{draft.key}</strong> was sent back.{' '}
                  <Link className="font-semibold underline" to={`/knowledge?item=${draft.id}`}>Open it on the Knowledge page</Link> to change it.
                </>
              );
            };
            // Nobody approved the draft yet. Reading it here and approving it is the same decision as adding it to the plan.
            const unread = draft && !chosen && draft.state === 'Proposed' && draft.currentRevisionId && draft.title === proposal.title &&
              draft.typeId === proposal.typeId && !outline.nodes.some((node) => node.itemId === draft.id) ? draft : null;
            const acceptBlock: ReactNode = generalBlock ?? (chosen || unread ? null : draftReason());
            const note = decisionNotes[proposal.id] ?? '';
            const blockId = `proposal-block-${proposal.id}`;
            return (
              <li key={proposal.id} className="rounded-lg border border-[var(--line)] bg-white p-3 text-sm">
                <p className="font-semibold">{proposal.key} · {proposal.title} <span className="text-xs text-[var(--muted)]">({proposal.status})</span></p>
                <p className="mt-1 text-xs text-[var(--muted)]">{proposal.rationale}</p>
                {proposal.status === 'Proposed' ? (
                  <div className="mt-3 space-y-2">
                    {unread ? <DraftContent tenantId={tenantId} itemId={unread.id} revisionId={unread.currentRevisionId!} /> : null}
                    <Deciders>
                      <div className="flex flex-wrap items-end gap-2">
                        <button
                          aria-describedby={acceptBlock ? blockId : undefined}
                          className="btn btn-primary text-xs"
                          disabled={acceptBlock !== null}
                          onClick={(event) => (unread
                            ? approveAndAdd(event, proposal.id, unread.id, unread.currentRevisionId!, note.trim())
                            : submit(event, `/proposals/${proposal.id}/decide`, { acceptedItemId: chosen, note: note.trim() || null }, `${proposal.key} is part of the plan now.`))}
                        >
                          {unread ? 'Approve and add to the plan' : 'Add to the plan'}
                        </button>
                        <button aria-describedby={generalBlock ? blockId : undefined} className="rounded-lg border border-[var(--line)] px-3 py-2 text-xs font-semibold disabled:opacity-50" disabled={generalBlock !== null} onClick={(event) => submit(event, `/proposals/${proposal.id}/decide`, { acceptedItemId: null, note: note.trim() || null }, 'Proposal rejected.')}>Reject</button>
                      </div>
                      <label className="block text-xs font-semibold">Reason (optional, kept on the proposal)
                        <input className="field mt-1 w-full" value={note} maxLength={2000} onChange={(event) => setDecisionNotes({ ...decisionNotes, [proposal.id]: event.target.value })} placeholder="Why you accept or reject it" />
                      </label>
                    </Deciders>
                    {acceptBlock ? (
                      <p id={blockId} className="text-xs text-amber-800">
                        {generalBlock ? 'Accept and Reject are unavailable: ' : 'Accept is unavailable: '}{acceptBlock}
                      </p>
                    ) : null}
                  </div>
                ) : (
                  <p className="mt-2 text-xs text-[var(--ink-soft)]">
                    {proposal.decisionNote
                      ? <><span className="font-semibold">Reviewer’s reason:</span> {proposal.decisionNote}</>
                      : proposal.status === 'Rejected'
                        ? 'Rejected. No reason was recorded.'
                        : null}
                  </p>
                )}
              </li>
            );
          })}
        </ul>
      </section>
    </div>
  );
}

/** What the proposed item says, so that it can be decided on without leaving the page. */
function DraftContent({ tenantId, itemId, revisionId }: { tenantId?: string; itemId: string; revisionId: string }) {
  const [content, setContent] = useState<string | null>(null);
  const [failed, setFailed] = useState(false);
  useEffect(() => {
    let cancelled = false;
    setContent(null);
    setFailed(false);
    apiFetch<KnowledgeRevision[]>(`/tenants/${tenantId}/knowledge/${itemId}/revisions`)
      .then((rows) => {
        if (cancelled) return;
        const revision = (Array.isArray(rows) ? rows : []).find((row) => row.id === revisionId);
        if (revision) setContent(revision.content);
        else setFailed(true);
      })
      .catch(() => !cancelled && setFailed(true));
    return () => {
      cancelled = true;
    };
  }, [tenantId, itemId, revisionId]);

  return (
    <div className="rounded-lg border border-[var(--line)] bg-[var(--paper)] px-4 py-3">
      {failed ? (
        <p role="alert" className="text-xs text-rose-800">What it says could not be read. <Link className="font-semibold underline" to={`/knowledge?item=${itemId}`}>Open it on the Knowledge page</Link> before you decide.</p>
      ) : content === null ? <p className="text-xs text-[var(--muted)]">Loading…</p> : <ContentView raw={content} />}
      <Link className="mt-2 inline-block text-xs font-semibold text-[var(--signal)] hover:underline" to={`/knowledge?item=${itemId}`}>Open or change it on the Knowledge page</Link>
    </div>
  );
}
