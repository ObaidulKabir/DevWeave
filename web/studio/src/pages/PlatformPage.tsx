import { useEffect, useState } from 'react';
import { Panel } from '../components/Panel';
import { apiFetch } from '../lib/api';
import { troubles, type PlatformFigures, type ProjectFigures } from '../lib/platform';
import { whenWords } from '../lib/workStatus';

/**
 * The platform's view (ADR-006): is each tenant's project working for its owner? It only watches. It shows names and numbers,
 * never what a tenant wrote, and it offers nothing to press that changes anything.
 */
export function PlatformPage() {
  const [figures, setFigures] = useState<PlatformFigures | null>(null);
  const [failed, setFailed] = useState(false);
  const [health, setHealth] = useState<{ poisoned: number; outboxLag: number } | null>(null);

  useEffect(() => {
    let gone = false;
    apiFetch<{ poisoned: number; outboxLag: number }>('/health/ready')
      .then((next) => !gone && typeof next?.poisoned === 'number' && setHealth(next))
      .catch(() => undefined);
    apiFetch<PlatformFigures>('/platform/figures')
      .then((next) => !gone && setFigures(next))
      .catch(() => !gone && setFailed(true));
    return () => {
      gone = true;
    };
  }, []);

  if (failed) return <p role="alert" className="panel rounded-2xl px-5 py-4 text-sm text-amber-900">The platform figures could not be read.</p>;
  if (!figures) return <p role="status" className="text-sm text-[var(--muted)]">Looking…</p>;

  const tenantName = (id: string) => figures.tenants.find((tenant) => tenant.id === id)?.name ?? id.slice(0, 8);
  const troubled = figures.projects.map((project) => ({ project, why: troubles(project) })).filter((entry) => entry.why.length > 0);

  return (
    <div className="space-y-6">
      <header>
        <h2 className="font-display text-3xl font-bold tracking-tight">Platform</h2>
        <p className="mt-1 text-sm text-[var(--muted)]">Is each tenant’s work going well for its owner? Names and numbers only; nothing here changes anything.</p>
        <p className="mt-2 text-sm">
          <strong>{figures.tenants.length}</strong> {figures.tenants.length === 1 ? 'tenant' : 'tenants'}, <strong>{figures.projects.length}</strong> {figures.projects.length === 1 ? 'project' : 'projects'}, <strong>{troubled.length}</strong> to look at.
        </p>
        {health ? (
          <p className={`mt-1 text-sm ${health.poisoned > 0 ? 'font-semibold text-amber-900' : 'text-[var(--muted)]'}`}>
            {health.poisoned > 0 ? `${health.poisoned} ${health.poisoned === 1 ? 'message cannot' : 'messages cannot'} be delivered.` : 'Every message is being delivered.'}
            {health.outboxLag > 0 ? ` ${health.outboxLag} waiting.` : ''}
          </p>
        ) : null}
      </header>

      <Panel title="To look at" subtitle="Stuck work, a decision waiting three days or more, or open work and no agent heard from for a week.">
        {troubled.length === 0 ? <p className="px-5 py-4 text-sm text-[var(--muted)]">Nothing stands out.</p> : (
          <ul className="divide-y divide-[var(--line)]" aria-label="To look at">
            {troubled.map(({ project, why }) => (
              <li key={project.projectId} className="px-5 py-3 text-sm">
                <p className="break-words font-semibold">{project.name} <span className="font-normal text-[var(--muted)]">· {tenantName(project.tenantId)}</span></p>
                <p className="mt-0.5 text-amber-900">{why.join(', ')}.</p>
              </li>
            ))}
          </ul>
        )}
      </Panel>

      {figures.tenants.map((tenant) => (
        <Panel key={tenant.id} title={tenant.name} subtitle={`Registered ${whenWords(tenant.registeredAt) ?? ''} · ${tenant.members} ${tenant.members === 1 ? 'member' : 'members'} · last activity ${whenWords(tenant.lastActivityAt) ?? 'never'}`}>
          <Projects projects={figures.projects.filter((project) => project.tenantId === tenant.id)} label={`Projects of ${tenant.name}`} />
        </Panel>
      ))}
    </div>
  );
}

const COLUMNS = ['Project', 'Plan', 'Open', 'Stuck', 'To check', 'To approve', 'Done, 30 days', 'Agent last heard'];

function Projects({ projects, label }: { projects: ProjectFigures[]; label: string }) {
  if (projects.length === 0) return <p className="px-5 py-4 text-sm text-[var(--muted)]">No projects.</p>;
  return (
    <div className="overflow-x-auto">
      <table className="w-full min-w-[40rem] text-left text-sm" aria-label={label}>
        <thead><tr className="text-xs text-[var(--muted)]">{COLUMNS.map((name) => <th key={name} scope="col" className="px-3 py-2 font-semibold first:pl-5">{name}</th>)}</tr></thead>
        <tbody className="divide-y divide-[var(--line)]">
          {projects.map((project) => (
            <tr key={project.projectId}>
              <th scope="row" className="break-words px-3 py-2 pl-5 font-semibold">{project.name}</th>
              <td className="px-3 py-2">{project.planLocked ? 'Locked' : 'Not locked'}</td>
              <td className="px-3 py-2">{project.openWork}</td>
              <td className={`px-3 py-2 ${project.stuckWork > 0 ? 'font-semibold text-amber-900' : ''}`}>{project.stuckWork}</td>
              <td className="px-3 py-2">{project.workToCheck}</td>
              <td className="px-3 py-2">{project.designToApprove}</td>
              <td className="px-3 py-2">{project.finishedLast30Days}</td>
              <td className="px-3 py-2">{whenWords(project.agentLastHeardAt) ?? 'never'}</td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  );
}
