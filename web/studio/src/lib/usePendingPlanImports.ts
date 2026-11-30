import { useEffect, useState } from 'react';
import { apiFetch } from './api';
import { useWorkspace } from '../workspace/WorkspaceContext';

/** Fired after a plan proposal is approved or rejected so the sidebar badge refreshes at once. */
export const PLAN_IMPORTS_CHANGED = 'devweave:plan-imports-changed';

const POLL_MS = 30_000;

/**
 * Number of plan import proposals waiting for an Owner decision on the current application. Refreshes
 * on a slow poll (agents submit proposals out of band) and immediately when a decision is recorded.
 */
export function usePendingPlanImports(): number {
  const { tenantId, project, live } = useWorkspace();
  const [pending, setPending] = useState(0);

  useEffect(() => {
    if (!live || !tenantId || !project) {
      setPending(0);
      return;
    }

    let cancelled = false;
    const url = `/tenants/${tenantId}/projects/${project.id}/plan-import-proposals/`;

    const load = () => {
      apiFetch<Array<{ status: string }>>(url)
        .then((rows) => {
          if (!cancelled) setPending((Array.isArray(rows) ? rows : []).filter((row) => row.status === 'Proposed').length);
        })
        .catch(() => {
          if (!cancelled) setPending(0);
        });
    };

    load();
    const timer = window.setInterval(load, POLL_MS);
    window.addEventListener(PLAN_IMPORTS_CHANGED, load);
    return () => {
      cancelled = true;
      window.clearInterval(timer);
      window.removeEventListener(PLAN_IMPORTS_CHANGED, load);
    };
  }, [tenantId, project, live]);

  return pending;
}
