import { useEffect, useState } from 'react';
import { Link } from 'react-router-dom';
import { apiFetch } from '../lib/api';
import { describeEdge, relationWords, useRelationPhrases, useRelationTypes, useTemplates } from '../lib/catalogue';
import { humanizeKey } from '../lib/content';
import { describeDetails } from '../lib/relations';
import { describeWork } from '../lib/workStatus';
import type { KnowledgeItem, KnowledgeRevision, Relationship, WorkItem } from '../lib/types';
import { useWorkspace } from '../workspace/WorkspaceContext';
import { ContentView } from './ContentView';
import { KnowledgeKindMark } from './KnowledgeKindMark';
import { StateBadge } from './StateBadge';

export type MapSelection = { kind: 'knowledge' | 'relation' | 'work'; id: string };

function KnowledgePeek({
  item,
  onOpen,
}: {
  item: KnowledgeItem;
  onOpen: () => void;
}) {
  const templates = useTemplates();
  return (
    <button
      type="button"
      onClick={onOpen}
      className="block w-full rounded-lg border border-[var(--line)] bg-white px-3 py-2 text-left hover:border-[var(--signal)]"
    >
      <span className="font-mono text-[11px] font-semibold text-[var(--muted)]">{item.key}</span>
      <span className="mt-0.5 block text-sm font-semibold leading-snug">{item.title}</span>
      <span className="mt-1.5 block">
        <KnowledgeKindMark typeId={item.typeId} templates={templates} />
      </span>
      {item.description?.trim() ? (
        <span className="mt-1 line-clamp-3 block text-xs leading-relaxed text-[var(--muted)]">{item.description.trim()}</span>
      ) : (
        <span className="mt-1 block text-xs italic text-[var(--muted)]">No description on this item.</span>
      )}
    </button>
  );
}

function KnowledgeReading({
  item,
  onSelect,
}: {
  item: KnowledgeItem;
  onSelect: (selection: MapSelection) => void;
}) {
  const { tenantId, live, knowledge, outline, relationships, workItems } = useWorkspace();
  const phrases = useRelationPhrases();
  const [revision, setRevision] = useState<KnowledgeRevision | null>(null);
  const templates = useTemplates();
  const [revisionStatus, setRevisionStatus] = useState<'idle' | 'loading' | 'ready' | 'empty' | 'error'>('idle');

  useEffect(() => {
    if (!live || !tenantId || !item.currentRevisionId) {
      setRevision(null);
      setRevisionStatus(item.currentRevisionId ? 'idle' : 'empty');
      return;
    }
    let cancelled = false;
    setRevision(null);
    setRevisionStatus('loading');
    apiFetch<KnowledgeRevision[]>(`/tenants/${tenantId}/knowledge/${item.id}/revisions`)
      .then((list) => {
        if (cancelled) return;
        const rows = Array.isArray(list) ? list : [];
        const current = rows.find((row) => row.id === item.currentRevisionId) ?? null;
        setRevision(current);
        setRevisionStatus(current?.content?.trim() ? 'ready' : 'empty');
      })
      .catch(() => {
        if (!cancelled) setRevisionStatus('error');
      });
    return () => {
      cancelled = true;
    };
  }, [item.id, item.currentRevisionId, live, tenantId]);

  const byId = new Map(knowledge.map((entry) => [entry.id, entry]));
  const node = outline.nodes.find((entry) => entry.itemId === item.id);
  const parent = node?.parentItemId ? byId.get(node.parentItemId) ?? null : null;
  const children = outline.nodes
    .filter((entry) => entry.parentItemId === item.id)
    .map((entry) => byId.get(entry.itemId))
    .filter((entry): entry is KnowledgeItem => Boolean(entry));
  const proposal = outline.proposals.find((entry) => entry.resolvedItemId === item.id)
    ?? outline.proposals.find((entry) => entry.key === item.key && entry.status === 'Proposed');
  const placedIds = new Set([parent?.id, ...children.map((child) => child.id)].filter((id): id is string => Boolean(id)));
  const edges = relationships.filter((edge) => {
    if (edge.status.toLowerCase() === 'revoked') return false;
    if (edge.sourceItemId !== item.id && edge.targetItemId !== item.id) return false;
    const otherId = edge.sourceItemId === item.id ? edge.targetItemId : edge.sourceItemId;
    return !placedIds.has(otherId);
  });
  const links = outline.links.filter((link) => link.knowledgeItemId === item.id);

  return (
    <div className="mt-4 space-y-4 text-sm">
      <div className="flex flex-wrap items-center gap-2">
        <KnowledgeKindMark typeId={item.typeId} templates={templates} />
        <span className="text-xs text-[var(--muted)]">revision {item.currentRevisionNumber}</span>
      </div>
      <div className="flex flex-wrap gap-2">
        <StateBadge label="status" value={item.state} />
        <StateBadge label="review" value={item.reviewState} />
        <StateBadge label="verify" value={item.verificationState} />
      </div>

      <section className="rounded-xl border border-[var(--line)] border-l-4 border-l-[var(--signal)] bg-white px-4 py-3" aria-labelledby="map-description-title">
        <h4 id="map-description-title" className="text-[11px] font-semibold uppercase tracking-wide text-[var(--muted)]">Description</h4>
        {item.description?.trim() ? (
          <p className="mt-2 whitespace-pre-wrap text-sm leading-relaxed text-[var(--ink)]">{item.description.trim()}</p>
        ) : (
          <p className="mt-2 text-sm italic text-[var(--muted)]">No description is stored on this item.</p>
        )}
      </section>

      {proposal?.rationale?.trim() ? (
        <section>
          <h4 className="text-[11px] font-semibold uppercase tracking-wide text-[var(--muted)]">Why it was proposed</h4>
          <p className="mt-1 whitespace-pre-wrap leading-relaxed">{proposal.rationale.trim()}</p>
        </section>
      ) : null}

      <section aria-labelledby="map-revision-title">
        <h4 id="map-revision-title" className="text-[11px] font-semibold uppercase tracking-wide text-[var(--muted)]">Recorded content</h4>
        {revisionStatus === 'loading' ? <p className="mt-1 text-xs text-[var(--muted)]">Loading the current revision…</p> : null}
        {revisionStatus === 'error' ? <p className="mt-1 text-xs text-rose-800">The current revision could not be loaded.</p> : null}
        {revisionStatus === 'empty' ? <p className="mt-1 text-xs italic text-[var(--muted)]">No revision content is stored yet.</p> : null}
        {revisionStatus === 'ready' && revision ? (
          <div className="mt-2 max-h-80 overflow-auto">
            {revision.reason?.trim() ? (
              <p className="mb-2 text-xs text-[var(--muted)]">Revision {revision.revisionNumber}: {revision.reason}</p>
            ) : null}
            <ContentView raw={revision.content} />
          </div>
        ) : null}
      </section>

      <section aria-labelledby="map-place-title">
        <h4 id="map-place-title" className="text-[11px] font-semibold uppercase tracking-wide text-[var(--muted)]">Where it sits</h4>
        <div className="mt-2 space-y-2">
          {parent ? (
            <div>
              <p className="mb-1 text-xs text-[var(--muted)]">Part of</p>
              <KnowledgePeek item={parent} onOpen={() => onSelect({ kind: 'knowledge', id: parent.id })} />
            </div>
          ) : (
            <p className="text-xs text-[var(--muted)]">{node ? 'This is a root of the plan outline.' : 'This item is not in the plan outline yet.'}</p>
          )}
          {children.length > 0 ? (
            <div>
              <p className="mb-1 text-xs text-[var(--muted)]">Broken down into</p>
              <div className="space-y-2">
                {children.map((child) => (
                  <KnowledgePeek key={child.id} item={child} onOpen={() => onSelect({ kind: 'knowledge', id: child.id })} />
                ))}
              </div>
            </div>
          ) : null}
        </div>
      </section>

      {edges.length > 0 ? (
        <section aria-labelledby="map-links-title">
          <h4 id="map-links-title" className="text-[11px] font-semibold uppercase tracking-wide text-[var(--muted)]">Connected knowledge</h4>
          <ul className="mt-2 space-y-2">
            {edges.map((edge) => {
              const outgoing = edge.sourceItemId === item.id;
              const otherId = outgoing ? edge.targetItemId : edge.sourceItemId;
              const other = byId.get(otherId);
              return (
                <li key={edge.id}>
                  <p className="mb-1 text-xs text-[var(--muted)]">
                    {(() => {
                      const { lead, trail } = describeEdge(edge.relationTypeCode, outgoing, phrases);
                      return lead ? `${lead} the item below` : `The item below ${trail}`;
                    })()}
                  </p>
                  {other ? (
                    <KnowledgePeek item={other} onOpen={() => onSelect({ kind: 'knowledge', id: other.id })} />
                  ) : (
                    <p className="text-xs text-[var(--muted)]">The other item is not in this project.</p>
                  )}
                </li>
              );
            })}
          </ul>
        </section>
      ) : null}

      <section aria-labelledby="map-work-title">
        <h4 id="map-work-title" className="text-[11px] font-semibold uppercase tracking-wide text-[var(--muted)]">Work that uses it</h4>
        {links.length === 0 ? (
          <p className="mt-1 text-xs text-[var(--muted)]">No work item is linked to this knowledge yet.</p>
        ) : (
          <ul className="mt-2 space-y-2">
            {links.map((link) => {
              const work = workItems.find((entry) => entry.id === link.workItemId);
              const older = Boolean(item.currentRevisionId && link.revisionId !== item.currentRevisionId);
              return (
                <li key={link.id}>
                  <button
                    type="button"
                    onClick={() => onSelect({ kind: 'work', id: link.workItemId })}
                    className="block w-full rounded-lg border border-[var(--line)] bg-white px-3 py-2 text-left hover:border-[var(--signal)]"
                  >
                    <span className="font-mono text-[11px] font-semibold text-[var(--muted)]">{work?.key ?? link.workItemId.slice(0, 8)}</span>
                    <span className="mt-0.5 block text-sm font-semibold">{work?.title ?? 'Work item'}</span>
                    {work?.description?.trim() ? (
                      <span className="mt-1 line-clamp-2 block text-xs leading-relaxed text-[var(--muted)]">{work.description.trim()}</span>
                    ) : null}
                    {older ? <span className="mt-1 block text-[11px] font-semibold text-amber-900">Built on an older revision</span> : null}
                  </button>
                </li>
              );
            })}
          </ul>
        )}
      </section>

      <p className="text-xs text-[var(--muted)]">
        <Link className="font-semibold text-[var(--signal)] hover:underline" to={`/knowledge?item=${item.id}`}>
          Open this item on the Knowledge page
        </Link>
      </p>
    </div>
  );
}

function RelationReading({
  relation,
  onSelect,
}: {
  relation: Relationship;
  onSelect: (selection: MapSelection) => void;
}) {
  const { knowledge } = useWorkspace();
  const phrases = useRelationPhrases();
  const details = describeDetails(relation.relationTypeCode, relation.details, useRelationTypes());
  const source = knowledge.find((item) => item.id === relation.sourceItemId);
  const target = knowledge.find((item) => item.id === relation.targetItemId);
  return (
    <div className="mt-4 space-y-3 text-sm">
      <p className="leading-relaxed">
        <span className="font-semibold">{source?.title ?? 'Unknown item'}</span>
        {' '}
        <span className="text-[var(--muted)]">{phrases.get(relation.relationTypeCode)?.phrase ?? relationWords(relation.relationTypeCode)}</span>
        {' '}
        <span className="font-semibold">{target?.title ?? 'Unknown item'}</span>
      </p>
      {details ? <p className="text-xs text-[var(--ink-soft)]">{details}</p> : null}
      {relation.rationale ? <p className="text-xs text-[var(--muted)]">Because: {relation.rationale}</p> : null}
      <StateBadge value={relation.status} />
      <div className="space-y-2">
        {source ? <KnowledgePeek item={source} onOpen={() => onSelect({ kind: 'knowledge', id: source.id })} /> : null}
        {target ? <KnowledgePeek item={target} onOpen={() => onSelect({ kind: 'knowledge', id: target.id })} /> : null}
      </div>
    </div>
  );
}

function WorkPeek({ work, onOpen }: { work: WorkItem; onOpen: () => void }) {
  return (
    <button
      type="button"
      onClick={onOpen}
      className="block w-full rounded-lg border border-[var(--line)] bg-white px-3 py-2 text-left hover:border-[var(--signal)]"
    >
      <span className="font-mono text-[11px] font-semibold text-[var(--muted)]">{work.key}</span>
      <span className="mt-0.5 block text-sm font-semibold leading-snug">{work.title}</span>
    </button>
  );
}

function WorkReading({
  work,
  onSelect,
}: {
  work: WorkItem;
  onSelect: (selection: MapSelection) => void;
}) {
  const { knowledge, outline, workItems, milestones } = useWorkspace();
  const status = describeWork(work, { items: workItems, nameOf: () => 'An agent' });
  const milestone = milestones.find((item) => item.id === work.milestoneId);
  const waits = (work.dependsOn ?? [])
    .map((id) => workItems.find((item) => item.id === id))
    .filter((item): item is WorkItem => Boolean(item));
  const unblocks = workItems.filter((item) => item.dependsOn?.includes(work.id));
  const linked = outline.links
    .filter((link) => link.workItemId === work.id)
    .map((link) => knowledge.find((item) => item.id === link.knowledgeItemId))
    .filter((item): item is KnowledgeItem => Boolean(item));
  return (
    <div className="mt-4 space-y-3 text-sm">
      <p>
        <strong>{status.short}.</strong> {status.explain}
      </p>
      <p className="text-xs text-[var(--muted)]">
        {milestone ? `${milestone.key} · ${milestone.title}` : 'No milestone'}
        {waits.length > 0 ? ` · waits for ${waits.map((item) => item.key).join(', ')}` : ' · nothing blocks it'}
      </p>
      <section className="rounded-xl border border-[var(--line)] border-l-4 border-l-amber-600 bg-white px-4 py-3">
        <h4 className="text-[11px] font-semibold uppercase tracking-wide text-[var(--muted)]">Description</h4>
        <p className="mt-2 whitespace-pre-wrap leading-relaxed">
          {work.description?.trim() || 'No description is stored on this work item.'}
        </p>
      </section>
      {waits.length > 0 ? (
        <section>
          <h4 className="text-[11px] font-semibold uppercase tracking-wide text-[var(--muted)]">Waits for</h4>
          <div className="mt-2 space-y-2">
            {waits.map((item) => (
              <WorkPeek key={item.id} work={item} onOpen={() => onSelect({ kind: 'work', id: item.id })} />
            ))}
          </div>
        </section>
      ) : null}
      {unblocks.length > 0 ? (
        <section>
          <h4 className="text-[11px] font-semibold uppercase tracking-wide text-[var(--muted)]">Unblocks</h4>
          <div className="mt-2 space-y-2">
            {unblocks.map((item) => (
              <WorkPeek key={item.id} work={item} onOpen={() => onSelect({ kind: 'work', id: item.id })} />
            ))}
          </div>
        </section>
      ) : null}
      {linked.length > 0 ? (
        <section>
          <h4 className="text-[11px] font-semibold uppercase tracking-wide text-[var(--muted)]">Knowledge it builds on</h4>
          <div className="mt-2 space-y-2">
            {linked.map((item) => (
              <KnowledgePeek key={item.id} item={item} onOpen={() => onSelect({ kind: 'knowledge', id: item.id })} />
            ))}
          </div>
        </section>
      ) : null}
      <p className="text-xs text-[var(--muted)]">
        <Link className="font-semibold text-[var(--signal)] hover:underline" to={`/work?item=${work.id}`}>Open it on the Work page</Link>
      </p>
    </div>
  );
}

export function MapInspector({
  selection,
  onSelect,
  onClear,
}: {
  selection: MapSelection | null;
  onSelect: (selection: MapSelection) => void;
  onClear: () => void;
}) {
  const { knowledge, relationships, workItems } = useWorkspace();
  const knowledgeItem = selection?.kind === 'knowledge' ? knowledge.find((item) => item.id === selection.id) : undefined;
  const relation = selection?.kind === 'relation' ? relationships.find((item) => item.id === selection.id) : undefined;
  const work = selection?.kind === 'work' ? workItems.find((item) => item.id === selection.id) : undefined;
  const record = knowledgeItem ?? relation ?? work;

  const kindLabel = knowledgeItem ? 'Knowledge' : relation ? 'Relation' : work ? 'Work item' : 'Reading';
  const title = knowledgeItem?.title ?? work?.title ?? (relation ? humanizeKey(relation.relationTypeCode) : 'Click a card to read it');
  const key = knowledgeItem?.key ?? work?.key ?? relation?.relationTypeCode;

  return (
    <div>
      <div className="flex flex-wrap items-start justify-between gap-2">
        <div className="min-w-0">
          <p className="text-[11px] font-semibold uppercase tracking-[0.16em] text-[var(--signal)]">{kindLabel}</p>
          <h3 className="font-display mt-1 text-lg font-bold leading-snug">{title}</h3>
          {record && key ? <p className="mt-1 font-mono text-xs font-semibold text-[var(--muted)]">{key}</p> : null}
        </div>
        {record ? (
          <button type="button" className="btn btn-ghost text-xs" onClick={onClear}>Clear</button>
        ) : null}
      </div>

      {knowledgeItem ? <KnowledgeReading item={knowledgeItem} onSelect={onSelect} /> : null}
      {relation ? <RelationReading relation={relation} onSelect={onSelect} /> : null}
      {work ? <WorkReading work={work} onSelect={onSelect} /> : null}
      {!record ? (
        <p className="mt-3 text-sm leading-relaxed text-[var(--muted)]">
          Click a knowledge card. Its description, the current revision, and the items around it open in this panel. Drag a card when a line is in the way.
        </p>
      ) : null}
    </div>
  );
}
