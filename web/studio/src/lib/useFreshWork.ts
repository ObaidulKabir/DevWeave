import { useEffect, useRef, useState } from 'react';
import { useWorkspace } from '../workspace/WorkspaceContext';
import { apiFetch } from './api';
import type { ConnectedRepository, WorkItem } from './types';

const POLL_MS = 20_000;

/** Whether the project listens to GitHub, null while that is not known, and whether a pull request title may name work. */
export interface GitHubListening {
  connected: boolean | null;
  readsTitles: boolean;
}

/**
 * Keeps the work up to date while somebody looks at it: agents and GitHub change it without anybody touching the page. Says
 * whether the project is connected to GitHub.
 */
export function useFreshWork(): GitHubListening {
  const { live, tenantId, project, workItems, setWorkItems } = useWorkspace();
  const projectId = project?.id;
  const shown = useRef(workItems);
  shown.current = workItems;
  const [listening, setListening] = useState<GitHubListening>({ connected: null, readsTitles: false });

  useEffect(() => {
    setListening({ connected: null, readsTitles: false });
    if (!live || !tenantId || !projectId) return;
    const base = `/tenants/${tenantId}/projects/${projectId}`;
    let gone = false;
    apiFetch<ConnectedRepository[]>(`${base}/repositories`)
      .then((list) => {
        if (!gone && Array.isArray(list)) setListening({ connected: list.length > 0, readsTitles: list.some((entry) => entry.pullRequestTitles === true) });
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

  return listening;
}
