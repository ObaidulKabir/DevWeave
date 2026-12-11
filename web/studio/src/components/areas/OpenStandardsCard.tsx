import { useEffect, useState } from 'react';
import { Link } from 'react-router-dom';
import { apiFetch } from '../../lib/api';
import { useWorkspace } from '../../workspace/WorkspaceContext';

/** What the server says about a topic that nobody decided yet. It lists those others depend on first. */
interface OpenTopic {
  topic: { id: string; title: string; domain: string; description?: string };
  default?: string | null;
  dependedOnBy: number;
}

const SHOWN = 4;

/**
 * The standards nobody has decided yet, such as the database or how people log in. They are shown in the order of how much
 * else depends on them, so the ones that are expensive to change later come first. Says nothing when everything is decided.
 */
export function OpenStandardsCard() {
  const { tenantId, project, live } = useWorkspace();
  const projectId = project?.id;
  const [open, setOpen] = useState<OpenTopic[] | null>(null);

  useEffect(() => {
    setOpen(null);
    if (!live || !tenantId || !projectId) return;
    let gone = false;
    apiFetch<OpenTopic[]>(`/tenants/${tenantId}/projects/${projectId}/spec/open-topics`)
      .then((rows) => !gone && setOpen(Array.isArray(rows) ? rows : []))
      .catch(() => !gone && setOpen([]));
    return () => {
      gone = true;
    };
  }, [live, tenantId, projectId]);

  if (!open || open.length === 0) return null;
  const first = open.slice(0, SHOWN);
  return (
    <section aria-labelledby="open-standards-title" className="panel rounded-2xl px-5 py-5 text-sm">
      <div className="flex flex-wrap items-baseline justify-between gap-2">
        <h2 id="open-standards-title" className="font-display text-lg font-bold">Standards still to decide ({open.length})</h2>
        <Link className="font-semibold text-[var(--signal)] hover:underline" to="/specifications">Open specifications →</Link>
      </div>
      <p className="mt-1 text-[var(--muted)]">Every agent follows what is decided here. The ones others depend on come first, because they are the costly ones to change later.</p>
      <ul className="mt-3 space-y-2">
        {first.map(({ topic, default: suggested, dependedOnBy }) => (
          <li key={topic.id} className="rounded-xl bg-[var(--paper)] px-4 py-2.5">
            <Link className="break-words font-semibold text-[var(--signal)] hover:underline" to="/specifications">{topic.title}</Link>
            <span className="ml-2 text-xs text-[var(--muted)]">{topic.domain}</span>
            {dependedOnBy > 0 ? <p className="mt-0.5 text-[var(--muted)]">{dependedOnBy === 1 ? 'One other standard depends' : `${dependedOnBy} other standards depend`} on it.</p> : null}
            {suggested ? <p className="mt-0.5 text-[var(--muted)]">The catalog recommends “{suggested}”.</p> : null}
          </li>
        ))}
      </ul>
      {open.length > SHOWN ? <p className="mt-2 text-xs text-[var(--muted)]">and {open.length - SHOWN} more</p> : null}
    </section>
  );
}
