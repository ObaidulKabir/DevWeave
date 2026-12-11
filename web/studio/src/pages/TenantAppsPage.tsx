import { FormEvent, useState } from 'react';
import { Link } from 'react-router-dom';
import { GettingStarted } from '../components/GettingStarted';
import { EmptyState, Panel } from '../components/Panel';
import { PlanCoverageLine } from '../components/PlanCoverageLine';
import { StateBadge } from '../components/StateBadge';
import { createTenantApplication, slugifyKey } from '../lib/apps';
import { formatWhen, shortId } from '../lib/format';
import { usePlanCoverage } from '../lib/usePlanCoverage';
import { useWorkspace } from '../workspace/WorkspaceContext';

/** The applications of the workspace: create one, choose the one to look at, and open its agents. */
export function TenantAppsPage() {
  const {
    tenantId,
    projects,
    project,
    setProjectId,
    live,
    busy,
    run,
    refreshProjects,
    refresh,
    managesWorkspace,
    knowledge,
  } = useWorkspace();

  const coverage = usePlanCoverage(projects);
  const [form, setForm] = useState({ name: '', key: '', description: '' });
  const [note, setNote] = useState<string | null>(null);
  // Set right after creating an application, to show the obvious next step.
  const [justCreated, setJustCreated] = useState<string | null>(null);

  async function onCreate(event: FormEvent) {
    event.preventDefault();
    if (!tenantId || !live) return;
    setNote(null);

    const created = await run(async () =>
      createTenantApplication(tenantId, {
        name: form.name,
        key: form.key || slugifyKey(form.name),
        description: form.description,
      }),
    );

    if (!created) return;
    setForm({ name: '', key: '', description: '' });
    await refreshProjects();
    setProjectId(created.id);
    setNote(`Application “${created.name}” is ready.`);
    setJustCreated(created.name);
    await refresh();
  }

  return (
    <div className="space-y-8">
      <section className="panel rounded-2xl px-6 py-6">
        <p className="text-[11px] font-semibold uppercase tracking-[0.18em] text-[var(--signal)]">
          Setup
        </p>
        <h2 className="font-display mt-2 text-3xl font-bold tracking-tight">Applications</h2>
        <p className="mt-2 max-w-2xl text-sm leading-relaxed text-[var(--muted)]">
          Each application is a project workspace: plan, knowledge, coordination, and the agents allowed to work in it.
          Open <span className="font-semibold text-[var(--ink)]">Manage Agents</span> on an application to register
          agents, issue API keys, and approve grants. MCP keys belong to this tenant
          {tenantId ? (
            <>
              {' '}
              (<span className="font-mono text-xs text-[var(--ink)]">{tenantId}</span>)
            </>
          ) : null}
          ; a push from another tenant will not appear here.
        </p>
        {!live ? (
          <p className="mt-4 text-sm text-amber-800">Sign in to load live applications for this tenant.</p>
        ) : null}
        {note ? (
          <div className="mt-4 rounded-xl border border-emerald-200 bg-emerald-50 px-4 py-3" role="status">
            <p className="text-sm font-semibold text-emerald-900">{note}</p>
            {justCreated ? (
              <p className="mt-1 text-sm text-emerald-950">
                Next, connect an agent so it can design the plan.{' '}
                <Link className="font-semibold underline" to="/agents">Connect an agent →</Link>
              </p>
            ) : null}
          </div>
        ) : null}
      </section>

      {knowledge.length === 0 ? <GettingStarted /> : null}

      <div className={`grid gap-6 ${managesWorkspace === false ? '' : 'xl:grid-cols-[minmax(0,22rem)_minmax(0,1fr)]'}`}>
        {managesWorkspace === false ? null : (
        <div className="order-2 xl:order-1" id="new-application">
        <Panel title="New application" subtitle="Creates a project under your tenant.">
          <form className="space-y-3 px-5 py-4" onSubmit={onCreate}>
            <label className="block space-y-1">
              <span className="text-xs font-semibold uppercase tracking-[0.12em] text-[var(--muted)]">Name</span>
              <input
                className="field text-sm"
                value={form.name}
                disabled={!live || busy}
                onChange={(event) => {
                  const name = event.target.value;
                  setForm((current) => ({
                    ...current,
                    name,
                    key: current.key || slugifyKey(name),
                  }));
                }}
                placeholder="Online Cake Shop"
                required
              />
            </label>
            <label className="block space-y-1">
              <span className="text-xs font-semibold uppercase tracking-[0.12em] text-[var(--muted)]">Key</span>
              <input
                className="field font-mono text-sm"
                value={form.key}
                disabled={!live || busy}
                onChange={(event) => setForm((current) => ({ ...current, key: event.target.value }))}
                placeholder="online-cake-shop"
                required
              />
            </label>
            <label className="block space-y-1">
              <span className="text-xs font-semibold uppercase tracking-[0.12em] text-[var(--muted)]">
                Description
              </span>
              <textarea
                className="field min-h-[4.5rem] text-sm"
                value={form.description}
                disabled={!live || busy}
                onChange={(event) => setForm((current) => ({ ...current, description: event.target.value }))}
                placeholder="What this application delivers"
              />
            </label>
            <button type="submit" className="btn btn-primary w-full" disabled={!live || busy}>
              {busy ? 'Creating…' : 'Create application'}
            </button>
          </form>
        </Panel>
        </div>
        )}

        <div className="order-1 xl:order-2">
        <Panel
          title="Working applications"
          subtitle={
            live
              ? `${projects.length} application${projects.length === 1 ? '' : 's'} in this tenant`
              : 'Preview'
          }
        >
          {projects.length === 0 ? (
            <EmptyState label="No applications in this tenant yet. Agent MCP credentials only create or fill the project they were issued for — confirm the tenant GUID matches Settings." />
          ) : (
            <ul className="divide-y divide-[var(--line)]">
              {projects.map((item) => {
                const active = item.id === project?.id;
                const plan = coverage?.find((row) => row.projectId === item.id);
                return (
                  <li key={item.id} className="flex flex-wrap items-center justify-between gap-4 px-5 py-4">
                    <div className="min-w-0">
                      <div className="flex flex-wrap items-center gap-2">
                        <p className="font-display text-lg font-semibold tracking-tight text-[var(--ink)]">
                          {item.name}
                        </p>
                        {active ? <StateBadge value="Active" /> : null}
                        {item.status ? <StateBadge value={item.status} /> : null}
                      </div>
                      <p className="mt-1 font-mono text-xs text-[var(--muted)]">
                        {item.key} · {shortId(item.id)}
                        {item.createdAt ? ` · ${formatWhen(item.createdAt)}` : ''}
                      </p>
                      {item.description ? (
                        <p className="mt-2 max-w-xl text-sm text-[var(--muted)]">{item.description}</p>
                      ) : null}
                      {plan ? <PlanCoverageLine coverage={plan} onOpen={() => setProjectId(item.id)} /> : null}
                    </div>
                    <div className="flex flex-wrap gap-2">
                      <button
                        type="button"
                        className="btn btn-ghost"
                        disabled={active}
                        onClick={() => setProjectId(item.id)}
                      >
                        {active ? 'Selected' : 'Select'}
                      </button>
                      <Link
                        className="btn btn-primary"
                        to={`/agents?projectId=${encodeURIComponent(item.id)}`}
                        onClick={() => setProjectId(item.id)}
                      >
                        Manage Agents
                      </Link>
                    </div>
                  </li>
                );
              })}
            </ul>
          )}
        </Panel>
        </div>
      </div>

      {project && live ? (
        <p className="panel rounded-2xl px-5 py-4 text-sm">
          You are looking at <strong>{project.name}</strong>. <Link className="font-semibold text-[var(--signal)] hover:underline" to="/today">See how it is going</Link>.
        </p>
      ) : null}
    </div>
  );
}
