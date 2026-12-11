import { useEffect, useState } from 'react';
import { useWorkspace } from '../workspace/WorkspaceContext';
import { apiFetch } from './api';
import type { PlanCoverage } from './types';

/** How the work of each application fits its locked plan, or null while that is not known. `fresh` changes when it has to be read again. */
export function usePlanCoverage(fresh?: unknown): PlanCoverage[] | null {
  const { tenantId, live } = useWorkspace();
  const [coverage, setCoverage] = useState<PlanCoverage[] | null>(null);

  useEffect(() => {
    if (!live || !tenantId) {
      setCoverage(null);
      return;
    }
    let cancelled = false;
    apiFetch<PlanCoverage[]>(`/tenants/${tenantId}/plan-coverage`)
      .then((rows) => !cancelled && setCoverage(Array.isArray(rows) ? rows : null))
      .catch(() => !cancelled && setCoverage(null));
    return () => {
      cancelled = true;
    };
  }, [live, tenantId, fresh]);

  return coverage;
}
