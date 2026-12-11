import { useEffect, useMemo, useState } from 'react';
import { Link } from 'react-router-dom';
import { apiFetch } from '../lib/api';
import { isDecided } from '../lib/sourceControl';
import { loadStoppedWork } from '../lib/stoppedWork';
import type { AgentGrant, AgentPrincipal, Campaign, CodebaseTarget, IntegrationQueueItem, WorkPackageStatus } from '../lib/types';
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

/**
 * Plan expansion proposals agents made under reviewed knowledge. They come back with the outline read
 * rather than from a list of their own, and stay proposed until an owner accepts or rejects them.
 */
function usePendingExpansionCount(): number {
  const { tenantId, project, live } = useWorkspace();
  const [pending, setPending] = useState(0);

  useEffect(() => {
    if (!live || !tenantId || !project) {
      setPending(0);
      return;
    }

    let cancelled = false;
    const load = () => {
      apiFetch<{ proposals?: Array<{ status: string }> }>(`/tenants/${tenantId}/projects/${project.id}/plan/`)
        .then((outline) => {
          if (!cancelled) setPending((outline?.proposals ?? []).filter((p) => p.status === 'Proposed').length);
        })
        .catch(() => {
          if (!cancelled) setPending(0);
        });
    };

    load();
    const timer = window.setInterval(load, POLL_MS);
    return () => {
      cancelled = true;
      window.clearInterval(timer);
    };
  }, [tenantId, project, live]);

  return pending;
}

/** Work or relations agents proposed; none of it is part of the plan until a person accepts it. */
function usePendingProposalCount(kind: 'work-proposals' | 'relation-proposals'): number {
  const { tenantId, project, live } = useWorkspace();
  const [pending, setPending] = useState(0);

  useEffect(() => {
    if (!live || !tenantId || !project) {
      setPending(0);
      return;
    }

    let cancelled = false;
    const load = () => {
      apiFetch<Array<{ status: string }>>(`/tenants/${tenantId}/projects/${project.id}/plan/${kind}`)
        .then((list) => {
          if (!cancelled) setPending((Array.isArray(list) ? list : []).filter((p) => p.status === 'Proposed').length);
        })
        .catch(() => {
          if (!cancelled) setPending(0);
        });
    };

    load();
    const timer = window.setInterval(load, POLL_MS);
    return () => {
      cancelled = true;
      window.clearInterval(timer);
    };
  }, [tenantId, project, live, kind]);

  return pending;
}

const OPEN_WORK = new Set(['Proposed', 'Available', 'Leased', 'Submitted']);
const NOTHING_WAITS = { integrations: 0, stopped: 0, blocked: 0, repositories: 0 };

/** What agents run into while they build: work to integrate, work a new plan stopped, work they are stuck on, and repositories they added. */
function useWaitingWhileBuilding() {
  const { tenantId, project, live, campaigns } = useWorkspace();
  const [waiting, setWaiting] = useState(NOTHING_WAITS);
  const projectId = project?.id;

  useEffect(() => {
    if (!live || !tenantId || !projectId) {
      setWaiting(NOTHING_WAITS);
      return;
    }
    let cancelled = false;
    const base = `/tenants/${tenantId}/projects/${projectId}`;
    const list = <T,>(path: string) => apiFetch<T[]>(`${base}${path}`).then((rows) => (Array.isArray(rows) ? rows : [])).catch(() => [] as T[]);
    const load = async () => {
      const running = (campaigns ?? []).filter((campaign: Campaign) => campaign.status === 'Active');
      const [queue, targets, stopped, packages] = await Promise.all([
        list<IntegrationQueueItem>('/coordination/integration-queue'),
        list<CodebaseTarget>('/coordination/codebase-targets'),
        loadStoppedWork(base).catch(() => null),
        Promise.all(running.map((campaign) => list<WorkPackageStatus>(`/coordination/campaigns/${campaign.id}/packages`))),
      ]);
      if (cancelled) return;
      setWaiting({
        integrations: queue.filter((item) => !isDecided(item.status)).length,
        stopped: (stopped?.packages ?? []).filter((entry) => entry.decision === null).length,
        blocked: packages.flat().filter((work) => OPEN_WORK.has(work.status) && work.latestWorkthrough?.kind === 'Blocked').length,
        repositories: targets.filter((target) => target.state === 'Proposed').length,
      });
    };
    void load();
    const timer = window.setInterval(() => void load(), POLL_MS);
    return () => {
      cancelled = true;
      window.clearInterval(timer);
    };
  }, [live, tenantId, projectId, campaigns]);

  return waiting;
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
  const { knowledge, workItems, evidence, live, project, outline } = useWorkspace();
  const planProposals = usePendingPlanImports();
  const expansions = usePendingExpansionCount();
  const proposedWork = usePendingProposalCount('work-proposals');
  const proposedRelations = usePendingProposalCount('relation-proposals');
  const grants = usePendingGrantCount();
  const building = useWaitingWhileBuilding();

  const { specDecisions, proposedKnowledge } = useMemo(() => {
    // The draft of an expansion is decided together with it, so it is not counted a second time.
    const expanding = new Set((outline?.proposals ?? []).filter((proposal) => proposal.status === 'Proposed').map((proposal) => proposal.key));
    const proposed = knowledge.filter((item) => item.state === 'Proposed' && !expanding.has(item.key));
    const spec = proposed.filter((item) => item.typeId === 'spec.decision').length;
    return { specDecisions: spec, proposedKnowledge: proposed.length - spec };
  }, [knowledge, outline]);

  // An agent reports work as done, but only a person verifies and approves it.
  const workToVerify = useMemo(
    () =>
      workItems.filter(
        (item) =>
          item.reportedState === 'Completed' &&
          (item.verificationState === 'Unverified' || item.approvalState === 'Pending'),
      ).length,
    [workItems],
  );
  // Work whose holder went quiet past what agents may take over: no agent will touch it, so a person must.
  const stuckWork = useMemo(
    () => workItems.filter((item) => item.claim?.state === 'NeedsAttention').length,
    [workItems],
  );
  const evidenceToReview = useMemo(
    () => evidence.filter((record) => record.reviewState === 'Unreviewed').length,
    [evidence],
  );

  const plural = (n: number, one: string, many: string) => `${n} ${n === 1 ? one : many}`;

  const items: ReviewItem[] = [
    {
      key: 'stopped-work',
      count: building.stopped,
      label: (n) => `${plural(n, 'piece of work', 'pieces of work')} stopped by the newest plan`,
      hint: 'Agents cannot go on with it until you say what happens to it.',
      to: '/plan-versions',
      action: 'Decide',
    },
    {
      key: 'blocked-work',
      count: building.blocked,
      label: (n) => `${plural(n, 'piece of work', 'pieces of work')} an agent is stuck on`,
      hint: 'The agent wrote what is missing. Usually the design has to say it.',
      to: '/source-control#work',
      action: 'See why',
    },
    {
      key: 'integrations',
      count: building.integrations,
      label: (n) => `${plural(n, 'request', 'requests')} to integrate work`,
      hint: 'Review, test and merge it on GitHub, then record that here.',
      to: '/source-control#integration',
      action: 'Open requests',
    },
    {
      key: 'repositories',
      count: building.repositories,
      label: (n) => `${plural(n, 'repository', 'repositories')} added by agents`,
      hint: 'No campaign starts from it until you accept it.',
      to: '/source-control#repositories',
      action: 'Review repositories',
    },
    {
      key: 'plan-proposals',
      count: planProposals,
      label: (n) => `${plural(n, 'plan proposal', 'plan proposals')} from agents`,
      hint: 'Nothing is created until you approve the bundle.',
      to: '/plan-import',
      action: 'Review plans',
    },
    {
      key: 'plan-expansions',
      count: expansions,
      label: (n) => `${plural(n, 'plan expansion proposal', 'plan expansion proposals')} from agents`,
      hint: 'An expansion stays a suggestion until you accept it into the outline.',
      to: '/plan-outline',
      action: 'Review expansions',
    },
    {
      key: 'work-proposals',
      count: proposedWork,
      label: (n) => `${plural(n, 'work item', 'work items')} proposed by agents`,
      hint: 'Proposed work is not claimable until you create it from the proposal.',
      to: '/work',
      action: 'Review proposed work',
    },
    {
      key: 'relation-proposals',
      count: proposedRelations,
      label: (n) => `${plural(n, 'relation', 'relations')} proposed by agents`,
      hint: 'A proposed relation is not part of the design until you accept it.',
      to: '/knowledge#relations',
      action: 'Review relations',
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
      hint: 'Includes specification overlays and bundles. Proposed items stay out of the governed plan until reviewed.',
      to: '/knowledge',
      action: 'Review knowledge',
    },
    {
      key: 'work-to-verify',
      count: workToVerify,
      label: (n) => `${plural(n, 'completed work item', 'completed work items')} to verify or approve`,
      hint: 'Agents report work as done; only a person verifies and approves it.',
      to: '/work',
      action: 'Verify work',
    },
    {
      key: 'stuck-work',
      count: stuckWork,
      label: (n) => `${plural(n, 'claimed work item', 'claimed work items')} stuck with no progress`,
      hint: 'The agent missed its own deadline and no other agent will take it. Release it to the pool or decide what to do.',
      to: '/work',
      action: 'Review stuck work',
    },
    {
      key: 'evidence',
      count: evidenceToReview,
      label: (n) => `${plural(n, 'evidence record', 'evidence records')} not yet reviewed`,
      hint: 'Evidence does not count toward acceptance until it is reviewed.',
      to: '/evidence',
      action: 'Review evidence',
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
      title={project?.mayManage === false ? 'Waiting for an Owner or Admin' : 'Awaiting your review'}
      subtitle={
        total > 0
          ? `${plural(total, 'decision', 'decisions')} waiting${project ? ` on ${project.name}` : ''}.`
          : 'No decision is waiting.'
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
