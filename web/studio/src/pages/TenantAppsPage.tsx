import { FormEvent, useEffect, useMemo, useState } from 'react';
import { Link } from 'react-router-dom';
import { AgentPushCallout } from '../components/AgentPushCallout';
import { AwaitingReviewPanel } from '../components/AwaitingReviewPanel';
import { GettingStarted } from '../components/GettingStarted';
import { EmptyState, Panel, Row } from '../components/Panel';
import { PlanVersionStatusCard } from '../components/PlanVersionStatusCard';
import { SpecStatusCard } from '../components/SpecStatusCard';
import { StateBadge } from '../components/StateBadge';
import { apiFetch } from '../lib/api';
import { createTenantApplication, slugifyKey } from '../lib/apps';
import { useTemplates } from '../lib/catalogue';
import { channelMessageCount } from '../lib/coordination';
import { formatWhen, shortId } from '../lib/format';
import { knowledgeKind } from '../lib/knowledgeKind';
import { humanizeMetric } from '../lib/metricLabels';
import type { CodebaseTarget } from '../lib/types';
import { useWorkspace } from '../workspace/WorkspaceContext';

/** Tenant home: working applications, with a clear path to manage Agents per app. */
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
  } = useWorkspace();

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
          Tenant dashboard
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

      <GettingStarted />

      <div className="grid gap-6 xl:grid-cols-[minmax(0,22rem)_minmax(0,1fr)]">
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

      {project ? <SelectedApplication /> : null}
    </div>
  );
}

const planningSteps = [
  {
    number: '01',
    title: 'Knowledge',
    question: 'What are we building, and why?',
    description: 'Capture requirements, decisions, constraints and success criteria as typed, versioned project information.',
    example: 'Example: K-01 goal → K-API module → K-02 create-task requirement.',
    to: '/knowledge',
    action: 'Explore knowledge',
  },
  {
    number: '02',
    title: 'Relations',
    question: 'How do those facts connect?',
    description: 'Trace directed, registered links between knowledge items to reveal dependencies and the impact of a change.',
    example: 'Example: K-04 supports K-03 (semantic); outline parent/child is separate.',
    to: '/relations',
    action: 'Explore relations',
  },
  {
    number: '03',
    title: 'Work',
    question: 'What must be delivered?',
    description: 'Organize milestones and work items with owners, dependencies and separate reporting, verification and approval.',
    example: 'Example: W-01 pinned to K-02 via a Plan Work link on Plan outline.',
    to: '/work',
    action: 'Plan work',
  },
] as const;

/** Status of the application chosen in the list above. */
function SelectedApplication() {
  const { tenantId, project, metrics, knowledge, workItems, evidence, activities, campaigns, channels, live } =
    useWorkspace();
  const templates = useTemplates();
  const postedMessages = useMemo(() => channelMessageCount(channels), [channels]);
  const [codebaseTargets, setCodebaseTargets] = useState<CodebaseTarget[]>([]);

  const cards = metrics.length
    ? metrics.slice(0, 4)
    : [
        { key: 'Knowledge items', value: knowledge.length, unit: 'items', includedPopulation: 'Current project' },
        { key: 'Work items', value: workItems.length, unit: 'items', includedPopulation: 'Current project' },
        { key: 'Evidence', value: evidence.length, unit: 'records', includedPopulation: 'Current project' },
        { key: 'Campaigns', value: campaigns.length, unit: 'active set', includedPopulation: 'Coordination plane' },
      ];

  useEffect(() => {
    let cancelled = false;
    if (!live || !tenantId || !project) {
      setCodebaseTargets([]);
      return;
    }
    apiFetch<CodebaseTarget[]>(
      `/tenants/${tenantId}/projects/${project.id}/coordination/codebase-targets`,
    )
      .then((rows) => {
        if (!cancelled) setCodebaseTargets(Array.isArray(rows) ? rows : []);
      })
      .catch(() => {
        if (!cancelled) setCodebaseTargets([]);
      });
    return () => {
      cancelled = true;
    };
  }, [live, tenantId, project]);

  if (!project) return null;

  return (
    <section aria-labelledby="selected-application-title" className="space-y-6">
      <div>
        <p className="text-[11px] font-semibold uppercase tracking-[0.18em] text-[var(--signal)]">Selected application</p>
        <h2 id="selected-application-title" className="font-display mt-1 text-3xl font-bold tracking-tight">
          {project.name}
        </h2>
        <p className="mt-2 max-w-2xl text-sm leading-relaxed text-[var(--muted)]">
          Source stays in the repository. This is the plan, knowledge, evidence and agent activity for the application you have selected.
        </p>
        <div className="mt-4 flex flex-wrap gap-2">
          <Link className="btn btn-primary" to="/knowledge">Browse knowledge</Link>
          <Link className="btn btn-ghost" to="/work">Open work board</Link>
          <Link className="btn btn-ghost" to="/plan-versions">Plan versions</Link>
          <Link className="btn btn-ghost" to="/live">Live operations</Link>
          <Link className="btn btn-ghost" to="/coordination">Coordination</Link>
        </div>
      </div>

      <AwaitingReviewPanel />
      <AgentPushCallout pendingPlanImports={0} channelMessageCount={postedMessages} />

      <div className="space-y-4">
        <div>
          <p className="text-[11px] font-semibold uppercase tracking-[0.18em] text-[var(--signal)]">Application planning</p>
          <h3 id="planning-flow-title" className="font-display mt-1 text-2xl font-bold">From an idea to a reviewable plan</h3>
          <p className="mt-2 max-w-3xl text-sm leading-relaxed text-[var(--muted)]">
            These are different records with different jobs. Start with the facts, connect them, then define delivery work.
            None of these steps automatically approves a plan or proves that implementation is complete.
          </p>
        </div>
        <div className="grid gap-4 md:grid-cols-3">
          {planningSteps.map((step) => (
            <article key={step.number} className="panel flex flex-col rounded-2xl p-5">
              <span className="font-mono text-xs font-semibold text-[var(--signal)]">{step.number} / 03</span>
              <h3 className="font-display mt-3 text-xl font-bold">{step.title}</h3>
              <p className="mt-1 text-sm font-semibold">{step.question}</p>
              <p className="mt-3 text-sm leading-relaxed text-[var(--muted)]">{step.description}</p>
              <p className="mt-4 rounded-lg bg-[var(--paper)] p-3 text-xs leading-relaxed text-[var(--muted)]">{step.example}</p>
              <Link className="mt-5 text-sm font-semibold text-[var(--signal)] hover:underline" to={step.to}>
                {step.action} →
              </Link>
            </article>
          ))}
        </div>
        <Link className="btn btn-primary" to="/plan-map">View whole plan diagram</Link>
        <p className="text-xs leading-relaxed text-[var(--muted)]">
          Planning work items are different from coordination WorkPackages. Relations connect knowledge items, not work items;
          reference supporting knowledge revisions explicitly when describing the work.
        </p>
      </div>

      <div className="grid gap-6 lg:grid-cols-2">
        <PlanVersionStatusCard />
        <SpecStatusCard />
      </div>

      <Panel
        title="Linked repositories"
        subtitle="Git-host identity only. Source and history stay in the remote. Campaigns pick a target on Coordination."
      >
        {codebaseTargets.length === 0 ? (
          <EmptyState label="No git repositories registered yet. Planning agents send owner/name + branch + SHA via propose_initial_plan or register_codebase_target." />
        ) : (
          <div className="divide-y divide-[var(--line)]">
            {codebaseTargets.map((target) => (
              <Row
                key={target.id}
                title={`${target.provider}:${target.repositoryId}`}
                subtitle={`${target.targetBranch} · ${target.baseCommitSha.slice(0, 12)}`}
                meta={
                  target.browseUrl ? (
                    <a className="text-xs font-semibold text-[var(--signal)] hover:underline" href={target.browseUrl} target="_blank" rel="noreferrer">
                      Open host
                    </a>
                  ) : (
                    <span className="font-mono text-[11px] text-[var(--muted)]">{target.canonicalRef}</span>
                  )
                }
              />
            ))}
          </div>
        )}
      </Panel>

      <div className="grid gap-4 sm:grid-cols-2 xl:grid-cols-4">
        {cards.map((metric) => (
          <article key={metric.key} className="panel min-w-0 rounded-2xl p-5">
            <p className="break-words text-sm text-[var(--muted)]" title={metric.key}>{humanizeMetric(metric.key)}</p>
            <p className="mt-3 font-display text-3xl font-bold">{metric.value}</p>
            <p className="mt-1 text-xs text-[var(--muted)]">{metric.includedPopulation}</p>
          </article>
        ))}
      </div>

      <div className="grid gap-6 xl:grid-cols-2">
        <Panel title="Activity timeline" subtitle="Recent provenance across the project (AC-11).">
          {activities.length === 0 ? (
            <EmptyState label="No activities yet." />
          ) : (
            <div className="divide-y divide-[var(--line)]">
              {activities.slice(0, 8).map((activity) => (
                <Row
                  key={activity.id}
                  title={`${activity.type} · ${activity.status}`}
                  subtitle={activity.purpose}
                  meta={<span className="text-xs text-[var(--muted)]">{formatWhen(activity.startedAt)}</span>}
                />
              ))}
            </div>
          )}
        </Panel>

        <Panel title="Knowledge snapshot" subtitle="Lifecycle and verification states stay independent (UI-03).">
          {knowledge.length === 0 ? (
            <EmptyState
              label={
                postedMessages > 0
                  ? 'No published knowledge yet. Agent payloads are on Coordination until Plan review is approved.'
                  : 'No knowledge items yet.'
              }
            />
          ) : (
            <div className="divide-y divide-[var(--line)]">
              {knowledge.slice(0, 6).map((item) => (
                <Row
                  key={item.id}
                  title={item.title}
                  subtitle={`${item.key} · ${knowledgeKind(item.typeId, templates).category} · ${knowledgeKind(item.typeId, templates).name}`}
                  meta={
                    <div className="flex flex-col items-end gap-1">
                      <StateBadge value={item.state} />
                      <StateBadge label="verify" value={item.verificationState} />
                    </div>
                  }
                />
              ))}
            </div>
          )}
        </Panel>
      </div>
    </section>
  );
}
