import type { ReactNode } from 'react';
import { Link } from 'react-router-dom';
import { describeEdge, useRelationPhrases } from '../lib/catalogue';
import type { KnowledgeItem } from '../lib/types';
import { useWorkspace } from '../workspace/WorkspaceContext';
import { StateBadge } from './StateBadge';

/**
 * What a reviewer needs to judge an item without opening five other pages: why an agent proposed it, where it sits in
 * the plan, what it is connected to and what work already builds on it.
 */
export function KnowledgeContext({ item }: { item: KnowledgeItem }) {
  const { knowledge, outline, relationships, workItems } = useWorkspace();
  const phrases = useRelationPhrases();
  const byId = new Map(knowledge.map((entry) => [entry.id, entry]));
  const label = (id: string) => {
    const found = byId.get(id);
    return found ? `${found.key} · ${found.title}` : id.slice(0, 8);
  };
  const itemLink = (id: string) => (
    <Link className="font-semibold text-[var(--signal)] hover:underline" to={`/knowledge?item=${id}`}>
      {label(id)}
    </Link>
  );

  const node = outline.nodes.find((entry) => entry.itemId === item.id);
  const parent = node?.parentItemId ?? null;
  const children = outline.nodes.filter((entry) => entry.parentItemId === item.id);
  // The rationale an agent gave when it proposed this item, whether or not the proposal was decided yet.
  const proposal = outline.proposals.find((entry) => entry.resolvedItemId === item.id)
    ?? outline.proposals.find((entry) => entry.key === item.key && entry.status === 'Proposed');
  const edges = relationships.filter(
    (edge) => edge.status === 'Active' && (edge.sourceItemId === item.id || edge.targetItemId === item.id),
  );
  const links = outline.links.filter((link) => link.knowledgeItemId === item.id);

  const rows: { title: string; body: ReactNode }[] = [];

  if (proposal?.rationale) {
    rows.push({
      title: 'Why it was proposed',
      body: <p className="whitespace-pre-wrap text-sm leading-relaxed">{proposal.rationale}</p>,
    });
  }

  rows.push({
    title: 'Where it sits in the plan',
    body: !node ? (
      <p className="text-sm text-[var(--muted)]">Not part of the plan outline yet. It becomes part of the plan when it is accepted into the outline.</p>
    ) : (
      <ul className="space-y-1 text-sm">
        <li>{parent ? <>Part of {itemLink(parent)}</> : <>This is the root of the plan.</>}</li>
        <li>
          {children.length === 0 ? (
            <span className="text-[var(--muted)]">Nothing is built underneath it yet.</span>
          ) : (
            <>Broken down into: {children.map((child, index) => (
              <span key={child.itemId}>{index > 0 ? ', ' : ''}{itemLink(child.itemId)}</span>
            ))}</>
          )}
        </li>
      </ul>
    ),
  });

  if (edges.length > 0) {
    rows.push({
      title: 'Connected to',
      body: (
        <ul className="space-y-1 text-sm">
          {edges.map((edge) => {
            const outgoing = edge.sourceItemId === item.id;
            const other = outgoing ? edge.targetItemId : edge.sourceItemId;
            const { lead, trail } = describeEdge(edge.relationTypeCode, outgoing, phrases);
            return (
              <li key={edge.id}>
                {lead ? <>{lead} {itemLink(other)}</> : <>{itemLink(other)} {trail}</>}
              </li>
            );
          })}
        </ul>
      ),
    });
  }

  rows.push({
    title: 'Work built from it',
    body: links.length === 0 ? (
      <p className="text-sm text-[var(--muted)]">No work is linked to this item yet.</p>
    ) : (
      <ul className="space-y-1 text-sm">
        {links.map((link) => {
          const work = workItems.find((entry) => entry.id === link.workItemId);
          const older = item.currentRevisionId && link.revisionId !== item.currentRevisionId;
          return (
            <li key={link.id} className="flex flex-wrap items-center gap-2">
              <span className="font-mono text-xs">{work?.key ?? link.workItemId.slice(0, 8)}</span>
              <span>{work?.title}</span>
              {work ? <StateBadge value={work.reportedState} /> : null}
              {older ? <span className="rounded bg-amber-100 px-1.5 py-0.5 text-[11px] font-semibold text-amber-900">built on an older revision</span> : null}
            </li>
          );
        })}
      </ul>
    ),
  });

  return (
    <section className="panel rounded-2xl p-5" aria-labelledby="context-title">
      <h3 id="context-title" className="font-display text-base font-bold">Understand it in context</h3>
      <dl className="mt-3 grid gap-4 md:grid-cols-2">
        {rows.map((row) => (
          <div key={row.title} className="rounded-xl border border-[var(--line)] bg-white px-4 py-3">
            <dt className="text-[11px] font-semibold uppercase tracking-wide text-[var(--muted)]">{row.title}</dt>
            <dd className="mt-1.5">{row.body}</dd>
          </div>
        ))}
      </dl>
    </section>
  );
}
