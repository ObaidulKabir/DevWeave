import { useEffect, useState } from 'react';
import { Link } from 'react-router-dom';
import { apiFetch } from '../lib/api';
import { usePendingPlanImports } from '../lib/usePendingPlanImports';
import { useWorkspace } from '../workspace/WorkspaceContext';

type Step = {
  id: string;
  title: string;
  /** What this step is, shown while it is the current one. */
  detail: string;
  done: boolean;
  /** Where the tenant acts on it. Absent when the step waits on an agent. */
  to?: string;
  action?: string;
};

/**
 * The path from an empty tenant to running work, with where this tenant is on it. Agents design and push the
 * project; the tenant creates the application, connects an agent, and then only reviews, locks and starts by
 * clicking. The first step that is not done is the current one and carries the single next action.
 */
export function GettingStarted() {
  const { tenantId, project, projects, knowledge, campaigns, live } = useWorkspace();
  const pendingPlans = usePendingPlanImports();
  const [agentCount, setAgentCount] = useState<number | null>(null);
  const [lockedVersions, setLockedVersions] = useState<number | null>(null);

  useEffect(() => {
    if (!live || !tenantId) {
      setAgentCount(null);
      setLockedVersions(null);
      return;
    }
    let cancelled = false;
    apiFetch<unknown[]>(`/tenants/${tenantId}/agents`)
      .then((list) => !cancelled && setAgentCount(Array.isArray(list) ? list.length : 0))
      .catch(() => !cancelled && setAgentCount(null));
    if (project) {
      apiFetch<unknown[]>(`/tenants/${tenantId}/projects/${project.id}/coordination/baselines`)
        .then((list) => !cancelled && setLockedVersions(Array.isArray(list) ? list.length : 0))
        .catch(() => !cancelled && setLockedVersions(null));
    }
    return () => {
      cancelled = true;
    };
  }, [live, tenantId, project?.id, knowledge.length, campaigns.length]);

  // The steps are an Owner's or Admin's. Nobody else can take them.
  if (!live || project?.mayManage === false) return null;

  const hasApp = projects.length > 0;
  const planArrived = knowledge.length > 0 || pendingPlans > 0;
  // Only approved items can be locked, so a locked plan was reviewed. What agents propose later waits under "Awaiting your review".
  const planReviewed = (lockedVersions ?? 0) > 0 || (knowledge.length > 0 && knowledge.every((item) => item.state !== 'Proposed'));

  const steps: Step[] = [
    {
      id: 'app',
      title: 'Create an application',
      detail: 'An application is the project your agents will plan and build.',
      done: hasApp,
      to: '/apps#new-application',
      action: 'Create application',
    },
    {
      id: 'agent',
      title: 'Connect an agent',
      detail: 'One click per role. It makes the agent, approves its access and gives you a key to paste into its MCP client.',
      done: (agentCount ?? 0) > 0,
      to: '/agents',
      action: 'Connect an agent',
    },
    {
      id: 'plan',
      title: 'Your agent designs the plan',
      detail: 'In its MCP client, ask the agent to break your requirements into knowledge, relations and work. It pushes them here as a proposal.',
      done: planArrived,
    },
    {
      id: 'review',
      title: 'Review and approve the plan',
      detail: 'Check what the agent proposed, untick anything you do not want, and approve.',
      done: planReviewed,
      to: '/plan-import',
      action: pendingPlans > 0 ? `Review ${pendingPlans} proposal${pendingPlans === 1 ? '' : 's'}` : 'Review plan',
    },
    {
      id: 'lock',
      title: 'Lock the plan version',
      detail: 'Freeze the approved plan so every agent works from the same version.',
      done: (lockedVersions ?? 0) > 0,
      to: '/plan-versions',
      action: 'Lock plan version',
    },
    {
      id: 'start',
      title: 'Start a campaign',
      detail: 'Agents then claim ready work in dependency order.',
      done: campaigns.length > 0,
      to: '/coordination',
      action: 'Start campaign',
    },
  ];

  const current = steps.find((step) => !step.done);
  if (!current) return null;
  const completed = steps.filter((step) => step.done).length;

  return (
    <section aria-labelledby="getting-started-title" className="panel rounded-2xl px-6 py-5">
      <div className="flex flex-wrap items-baseline justify-between gap-2">
        <h2 id="getting-started-title" className="font-display text-lg font-bold">Getting started</h2>
        <p className="text-xs text-[var(--muted)]">{completed} of {steps.length} done</p>
      </div>
      <ol className="mt-3 space-y-2">
        {steps.map((step, index) => {
          const isCurrent = step.id === current.id;
          return (
            <li
              key={step.id}
              aria-current={isCurrent ? 'step' : undefined}
              className={`flex gap-3 rounded-xl px-3 py-2 ${isCurrent ? 'border border-teal-200 bg-teal-50/60' : ''}`}
            >
              <span
                aria-hidden="true"
                className={`mt-0.5 flex h-6 w-6 shrink-0 items-center justify-center rounded-full text-xs font-bold ${
                  step.done ? 'bg-emerald-100 text-emerald-800' : isCurrent ? 'bg-[var(--signal)] text-white' : 'bg-slate-100 text-slate-500'
                }`}
              >
                {step.done ? '✓' : index + 1}
              </span>
              <div className="min-w-0 flex-1">
                <p className={`text-sm font-semibold ${step.done ? 'text-[var(--muted)]' : 'text-[var(--ink)]'}`}>
                  {step.title}
                  <span className="sr-only">{step.done ? ' (done)' : isCurrent ? ' (current step)' : ''}</span>
                </p>
                {isCurrent ? (
                  <>
                    <p className="mt-0.5 text-sm text-[var(--ink-soft)]">{step.detail}</p>
                    {step.to ? (
                      <Link className="btn btn-primary mt-2 inline-block text-sm" to={step.to}>{step.action}</Link>
                    ) : (
                      <p className="mt-2 text-xs font-semibold text-teal-900">Waiting for your agent. Nothing for you to do yet.</p>
                    )}
                  </>
                ) : null}
              </div>
            </li>
          );
        })}
      </ol>
    </section>
  );
}
