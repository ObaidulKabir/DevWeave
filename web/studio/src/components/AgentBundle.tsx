import { useEffect, useState } from 'react';
import { Link } from 'react-router-dom';
import { apiFetch } from '../lib/api';
import { knowledgeTypeLabel } from '../lib/content';
import { useWorkspace } from '../workspace/WorkspaceContext';
import { ContentView } from './ContentView';

interface BundleItem {
  id: string;
  key: string;
  title: string;
  typeId: string;
  type?: string | null;
  revisionNumber?: number | null;
  approved: boolean;
  connections: string[];
  content?: unknown;
  clipped?: boolean | null;
  noContentYet?: boolean | null;
  /** Why the content is not given, when it may not be. */
  contentWithheld?: string | null;
  /** What reviewers asked about an item to build, and were told. */
  answers?: { about?: string | null; question: string; answer: string }[] | null;
}

export interface Bundle {
  warnings: string[];
  sections: { section: string; title: string; items: BundleItem[] }[];
  technology: string[];
  leftOut: { id: string; key: string; title: string }[];
  withheld?: number | null;
  /** How a pull request is found, when the project listens to GitHub. */
  pullRequestRule?: string | null;
}

const LIMITS = ['Public', 'Internal', 'Confidential', 'Restricted'] as const;

/**
 * Exactly what an agent is given when it claims this work, or when it would build this item. A person reads it to see
 * whether the design says enough. It is fetched when it is opened.
 */
export function AgentBundle({ workItemId, knowledgeItemId }: { workItemId?: string; knowledgeItemId?: string }) {
  const { tenantId, project, live } = useWorkspace();
  // The project's id, not the project: a workspace refresh makes a new object, and must not reload an open bundle.
  const projectId = project?.id;
  const [open, setOpen] = useState(false);
  const [limit, setLimit] = useState<(typeof LIMITS)[number]>('Internal');
  const [bundle, setBundle] = useState<Bundle | null>(null);
  const [failed, setFailed] = useState(false);
  const subject = workItemId ? `workItemId=${workItemId}` : `knowledgeItemId=${knowledgeItemId}`;

  useEffect(() => {
    if (!open || !live || !tenantId || !projectId) return;
    let cancelled = false;
    setBundle(null);
    setFailed(false);
    apiFetch<Bundle>(`/tenants/${tenantId}/projects/${projectId}/plan/bundle?${subject}&classification=${limit}`)
      .then((next) => {
        if (!cancelled) setBundle(next);
      })
      .catch(() => {
        if (!cancelled) setFailed(true);
      });
    return () => {
      cancelled = true;
    };
  }, [open, live, tenantId, projectId, subject, limit]);

  if (!live) return null;
  return (
    <details className="mt-3 rounded-xl border border-[var(--line)] bg-white px-4 py-3" onToggle={(event) => setOpen(event.currentTarget.open)}>
      <summary className="cursor-pointer text-sm font-semibold">What an agent receives</summary>
      <div className="mt-3 space-y-4">
        <label className="flex flex-wrap items-center gap-2 text-xs text-[var(--muted)]">
          For an agent that may read up to
          <select className="field w-auto py-1 text-xs" value={limit} onChange={(event) => setLimit(event.target.value as (typeof LIMITS)[number])}>
            {LIMITS.map((name) => <option key={name}>{name}</option>)}
          </select>
        </label>
        {failed ? <p role="alert" className="text-sm text-rose-800">This could not be loaded. Check the API and your project access.</p> : null}
        {!bundle && !failed ? <p className="text-sm text-[var(--muted)]">Loading…</p> : null}
        {bundle ? <BundleBody bundle={bundle} /> : null}
      </div>
    </details>
  );
}

function BundleBody({ bundle }: { bundle: Bundle }) {
  return (
    <>
      {bundle.warnings.length > 0 ? (
        <div className="rounded-lg bg-amber-50 px-3 py-2 text-xs text-amber-900">
          <p className="font-semibold">What the agent is warned about</p>
          <ul className="mt-1 list-disc space-y-1 pl-4">
            {bundle.warnings.map((warning) => <li key={warning}>{warning}</li>)}
          </ul>
        </div>
      ) : null}
      {bundle.withheld ? (
        <p className="text-xs text-[var(--muted)]">
          {bundle.withheld === 1 ? '1 connected item is' : `${bundle.withheld} connected items are`} classified above this limit. The agent does not see{' '}
          {bundle.withheld === 1 ? 'it' : 'them'}, and is not told.
        </p>
      ) : null}
      {bundle.sections.map((section) => (
        <section key={section.section}>
          <h4 className="text-[11px] font-semibold uppercase tracking-wide text-[var(--muted)]">{section.title}</h4>
          <ul className="mt-1 space-y-2">
            {section.items.map((item) => <Item key={item.id} item={item} />)}
          </ul>
        </section>
      ))}
      {bundle.technology.length > 0 ? (
        <section>
          <h4 className="text-[11px] font-semibold uppercase tracking-wide text-[var(--muted)]">Technology to use</h4>
          <p className="mt-1 text-xs">{bundle.technology.join(' · ')}</p>
        </section>
      ) : null}
      {bundle.pullRequestRule ? (
        <section>
          <h4 className="text-[11px] font-semibold uppercase tracking-wide text-[var(--muted)]">For its pull request</h4>
          <p className="mt-1 text-xs">{bundle.pullRequestRule}</p>
        </section>
      ) : null}
      {bundle.leftOut.length > 0 ? (
        <p className="text-xs text-[var(--muted)]">
          Too long to include, so only named; the agent can read each one: {bundle.leftOut.map((item) => `${item.key} · ${item.title}`).join('; ')}
        </p>
      ) : null}
    </>
  );
}

function Item({ item }: { item: BundleItem }) {
  const [showContent, setShowContent] = useState(false);
  const hasContent = item.content !== undefined && item.content !== null;
  return (
    <li className="text-sm">
      <div className="flex flex-wrap items-baseline gap-x-2">
        <Link className="font-semibold text-[var(--signal)] hover:underline" to={`/knowledge?item=${item.id}`}>{item.key} · {item.title}</Link>
        <span className="text-xs text-[var(--muted)]">
          {item.type ?? knowledgeTypeLabel(item.typeId)}
          {item.revisionNumber ? `, revision ${item.revisionNumber}` : ''}
        </span>
        {hasContent && !item.approved ? <span className="rounded bg-amber-100 px-1.5 py-0.5 text-[11px] font-semibold text-amber-900">not approved yet</span> : null}
        {item.noContentYet ? <span className="rounded bg-amber-100 px-1.5 py-0.5 text-[11px] font-semibold text-amber-900">nothing written yet</span> : null}
        {hasContent ? (
          <span className="text-xs font-semibold">
            <button type="button" className="text-[var(--signal)] hover:underline" aria-expanded={showContent} aria-label={`${showContent ? 'Hide' : 'Show'} the content of ${item.key}`} onClick={() => setShowContent(!showContent)}>
              {showContent ? 'Hide content' : 'Show content'}
            </button>
          </span>
        ) : item.noContentYet || item.contentWithheld ? null : (
          <span className="text-xs text-[var(--muted)]">named only</span>
        )}
      </div>
      {item.connections.map((connection) => <p key={connection} className="text-xs text-[var(--muted)]">{connection}</p>)}
      {item.contentWithheld ? <p className="text-xs text-amber-800">{item.contentWithheld}</p> : null}
      {item.answers?.map((entry) => (
        <p key={entry.question} className="text-xs text-[var(--muted)]">
          Asked in review: {entry.question} <span className="text-[var(--ink-soft)]">Answer: {entry.answer}</span>
        </p>
      ))}
      {showContent && hasContent ? (
        <div className="mt-2">
          {item.clipped ? <p className="text-xs text-amber-800">Too long, so the agent gets the start of it.</p> : null}
          <ContentView raw={typeof item.content === 'string' ? item.content : JSON.stringify(item.content, null, 2)} />
        </div>
      ) : null}
    </li>
  );
}
