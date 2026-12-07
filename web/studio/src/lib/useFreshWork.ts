import { useEffect, useRef, useState } from 'react';
import { useWorkspace } from '../workspace/WorkspaceContext';
import { apiFetch } from './api';
import type { ConnectedRepository, WorkItem } from './types';

const POLL_MS = 20_000;

/**
 * Keeps the work up to date while somebody looks at it: agents and GitHub change it without anybody touching the page. Says
 * whether the project is connected to GitHub, or null while that is not known.
 */
export function useFreshWork(): boolean | null {
  const { live, tenantId, project, workItems, setWorkItems } = useWorkspace();
  const projectId = project?.id;
  const shown = useRef(workItems);
  shown.current = workItems;
  const [connected, setConnected] = useState<boolean | null>(null);

  useEffect(() => {
    setConnected(null);
    if (!live || !tenantId || !projectId) return;
    const base = `/tenants/${tenantId}/projects/${projectId}`;
    let gone = false;
    apiFetch<ConnectedRepository[]>(`${base}/repositories`)
      .then((list) => {
        if (!gone && Array.isArray(list)) setConnected(list.length > 0);
      })
      .catch(() => undefined);

    async function load() {
      if (document.visibilityState === 'hidden') return;
      const before = shown.current;
      const list = await apiFetch<WorkItem[]>(`${base}/work-items`).catch(() => null);
      // Somebody decided something in the meantime, and the page was read again after that. This answer is older.
      if (!gone && Array.isArray(list) && shown.current === before) setWorkItems(list);
    }
    void load();
    const timer = window.setInterval(() => void load(), POLL_MS);
    const look = () => void load();
    document.addEventListener('visibilitychange', look);
    return () => {
      gone = true;
      window.clearInterval(timer);
      document.removeEventListener('visibilitychange', look);
    };
  }, [live, tenantId, projectId, setWorkItems]);

  return connected;
}
