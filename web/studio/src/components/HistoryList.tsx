import { useEffect, useState } from 'react';
import { apiFetch } from '../lib/api';
import { historyDetail, historyWords } from '../lib/history';
import type { HistoryEntry } from '../lib/types';
import { whenWords } from '../lib/workStatus';
import { useWorkspace } from '../workspace/WorkspaceContext';
import { EmptyState } from './Panel';

/** Who did what in the project, newest first. */
export function HistoryList({ limit }: { limit: number }) {
  const { tenantId, project, live } = useWorkspace();
  /** Null until it is read, or when it could not be. */
  const [entries, setEntries] = useState<HistoryEntry[] | null>(null);
  const [failed, setFailed] = useState(false);
  const projectId = project?.id;

  useEffect(() => {
    setEntries(null);
    setFailed(false);
    if (!live || !tenantId || !projectId) return;
    let cancelled = false;
    apiFetch<HistoryEntry[]>(`/tenants/${tenantId}/projects/${projectId}/history?limit=${limit}`)
      .then((rows) => !cancelled && setEntries(Array.isArray(rows) ? rows : []))
      .catch(() => !cancelled && setFailed(true));
    return () => {
      cancelled = true;
    };
  }, [live, tenantId, projectId, limit]);

  if (failed) return <p role="alert" className="px-5 py-5 text-sm text-rose-800">What happened could not be read. Reload the page to try again.</p>;
  if (entries === null) return <EmptyState label={live ? 'Loading…' : 'Connect a live project to see what happened.'} />;
  if (entries.length === 0) return <EmptyState label="Nothing happened in this project yet." />;
  return (
    <ol className="divide-y divide-[var(--line)]">
      {entries.map((entry) => {
        const detail = historyDetail(entry);
        return (
          <li key={entry.id} className="px-5 py-3 text-sm">
            <p className="break-words">
              <span className="font-semibold">{entry.actor}</span>
              {entry.byAgent ? <span className="text-[var(--muted)]"> (agent)</span> : null}{' '}
              {historyWords(entry)}
              {entry.subject ? <span className="font-semibold"> {entry.subject}</span> : null}
            </p>
            {detail ? <p className="mt-0.5 break-words text-[var(--muted)]">{detail}</p> : null}
            <p className="mt-0.5 text-xs text-[var(--muted)]">{whenWords(entry.at)}</p>
          </li>
        );
      })}
    </ol>
  );
}
