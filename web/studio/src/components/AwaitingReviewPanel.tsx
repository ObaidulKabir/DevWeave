import { useEffect, useMemo, useState } from 'react';
import { Link } from 'react-router-dom';
import { apiFetch } from '../lib/api';
import type { AgentGrant, AgentPrincipal } from '../lib/types';
import { usePendingPlanImports } from '../lib/usePendingPlanImports';
import { useWorkspace } from '../workspace/WorkspaceContext';
import { Panel } from './Panel';

const POLL_MS = 30_000;

/** Agent grants a human has not approved yet. Grants are tenant-wide, so this ignores the project. */
function usePendingGrantCount(): number {
  const { tenantId, live } = useWorkspace();
  const [pending, setPending] = useState(0);

  useEffect(() => {
    if (!live || !tenantId) {
      setPending(0);
      return;
    }

    let cancelled = false;
    const load = async () => {
      try {
        const agents = await apiFetch<AgentPrincipal[]>(`/tenants/${tenantId}/agents`);
        const lists = await Promise.all(
          (Array.isArray(agents) ? agents : []).map((agent) =>
            apiFetch<AgentGrant[]>(`/tenants/${tenantId}/agents/${agent.id}/grants`).catch(() => [] as AgentGrant[]),
          ),
        );
        if (!cancelled) setPending(lists.flat().filter((grant) => grant.status === 'Proposed').length);
      } catch {
        if (!cancelled) setPending(0);
      }
    };

    void load();
    const timer = window.setInterval(() => void load(), POLL_MS);
    return () => {
      cancelled = true;
      window.clearInterval(timer);
    };
  }, [tenantId, live]);

  return pending;
}

type ReviewItem = {
  key: string;
  count: number;
  label: (count: number) => string;
  hint: string;
  to: string;
  action: string;
};

/**
 * One place for every decision that is waiting on an Owner: plan proposals, specification decisions,
 * other proposed knowledge, and agent grants. Each row links to the page where it is decided.
 */
export function AwaitingReviewPanel() {
  const { knowledge, live, project } = useWorkspace();
  const planProposals = usePendingPlanImports();
  const grants = usePendingGrantCount();

  const { specDecisions, proposedKnowledge } = useMemo(() => {
    const proposed = knowledge.filter((item) => item.state === 'Proposed');
    const spec = proposed.filter((item) => item.typeId === 'spec.decision').length;
    return { specDecisions: spec, proposedKnowledge: proposed.length - spec };
  }, [knowledge]);

  const plural = (n: number, one: string, many: string) => `${n} ${n === 1 ? one : many}`;

  const items: ReviewItem[] = [
    {
      key: 'plan-proposals',
      count: planProposals,
      label: (n) => `${plural(n, 'plan proposal', 'plan proposals')} from agents`,
      hint: 'Nothing is created until you approve the bundle.',
      to: '/plan-import',
      action: 'Review plans',
    },
    {
      key: 'spec-decisions',
      count: specDecisions,
      label: (n) => `${plural(n, 'specification decision', 'specification decisions')} to approve`,
      hint: 'A proposed decision does not bind until a person approves it.',
      to: '/specifications',
      action: 'Review decisions',
    },
    {
      key: 'knowledge',
      count: proposedKnowledge,
      label: (n) => `${plural(n, 'proposed knowledge item', 'proposed knowledge items')}`,
      hint: 'Proposed items stay out of the governed plan until reviewed.',
      to: '/knowledge',
      action: 'Review knowledge',
    },
    {
      key: 'grants',
      count: grants,
      label: (n) => `${plural(n, 'agent grant', 'agent grants')} waiting for approval`,
      hint: 'A proposed grant has no effect until an Owner approves it.',
      to: '/agents',
      action: 'Approve grants',
    },
  ];

  const waiting = items.filter((item) => item.count > 0);
  const total = waiting.reduce((sum, item) => sum + item.count, 0);

  if (!live) return null;

  return (
    <Panel
      title="Awaiting your review"
      subtitle={
        total > 0
          ? `${plural(total, 'decision', 'decisions')} waiting${project ? ` on ${project.name}` : ''}.`
          : 'Everything agents proposed has been decided.'
      }
    >
      {waiting.length === 0 ? (
        <p className="px-5 py-6 text-sm text-[var(--muted)]">Nothing is waiting for your review.</p>
      ) : (
        <ul className="divide-y divide-[var(--line)]" aria-label="Decisions waiting for review">
          {waiting.map((item) => (
            <li key={item.key} className="flex flex-wrap items-center justify-between gap-3 px-5 py-3">
              <div className="min-w-0">
                <p className="text-sm font-semibold text-[var(--ink)]">{item.label(item.count)}</p>
                <p className="mt-0.5 text-xs text-[var(--muted)]">{item.hint}</p>
              </div>
              <Link className="btn btn-primary text-xs" to={item.to}>
                {item.action}
              </Link>
            </li>
          ))}
        </ul>
      )}
    </Panel>
  );
}
