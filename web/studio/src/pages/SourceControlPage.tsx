import { useCallback, useEffect, useRef, useState } from 'react';
import { Link, useLocation } from 'react-router-dom';
import { ControlsSection } from '../components/source-control/ControlsSection';
import { PinsSection } from '../components/source-control/PinsSection';
import { RepositoriesSection } from '../components/source-control/RepositoriesSection';
import { SetupSection } from '../components/source-control/SetupSection';
import { WorkBoard } from '../components/source-control/WorkBoard';
import { apiFetch } from '../lib/api';
import { isDecided, withoutDoubles, workRows } from '../lib/sourceControl';
import type { Campaign, ChangeSet, CodebaseTarget, ConnectedRepository, IntegrationEntry, IntegrationQueueItem, MergeReadiness, ProjectReference, SourceControlFinding, WorkPackageStatus } from '../lib/types';
import { useFreshWork } from '../lib/useFreshWork';
import { usePrincipalLabels } from '../lib/usePrincipalLabels';
import { SOURCE_CONTROL_TABS, tabOf, withoutWork, workFlow } from '../lib/workFlow';
import { useWorkspace } from '../workspace/WorkspaceContext';

/** A list is null when it could not be read. That is not the same as having nothing in it. */
interface Loaded {
  pointers: CodebaseTarget[] | null;
  campaigns: Campaign[] | null;
  packages: WorkPackageStatus[];
  changeSets: ChangeSet[] | null;
  queue: IntegrationQueueItem[] | null;
  findings: SourceControlFinding[] | null;
  merges: MergeReadiness[] | null;
  references: ProjectReference[];
  integrations: IntegrationEntry[];
}

async function list<T>(path: string): Promise<T[] | null> {
  const answer = await apiFetch<T[]>(path).catch(() => null);
  return Array.isArray(answer) ? answer : null;
}

/** Everything about a project's repositories, commits, pull requests and integrations, in one place (ADR-003). */
export function SourceControlPage() {
  const { tenantId, project, live, connection, workItems } = useWorkspace();
  const projectId = project?.id;
  const { hash } = useLocation();
  const nameOf = usePrincipalLabels();
  const gitHub = useFreshWork();
  const [loaded, setLoaded] = useState<Loaded | null>(null);
  const [connections, setConnections] = useState<ConnectedRepository[] | null>(null);
  const [watching, setWatching] = useState<boolean | null>(null);
  const base = `/tenants/${tenantId}/projects/${projectId}`;
  const ready = Boolean(live && tenantId && projectId);
  /** Counts the times the page asked. An answer that another question has overtaken is thrown away. */
  const asked = useRef(0);

  const load = useCallback(async () => {
    asked.current += 1;
    const turn = asked.current;
    const [pointers, campaigns, changeSets, queue, findings, merges, references, integrations] = await Promise.all([
      list<CodebaseTarget>(`${base}/coordination/codebase-targets?includeRetired=true`),
      list<Campaign>(`${base}/coordination/campaigns`),
      list<ChangeSet>(`${base}/coordination/change-sets`),
      list<IntegrationQueueItem>(`${base}/coordination/integration-queue`),
      list<SourceControlFinding>(`${base}/source-control/findings`),
      list<MergeReadiness>(`${base}/source-control/merge-readiness`),
      list<ProjectReference>(`${base}/references`),
      // Only workspace Owners and Admins can read the registry. Everybody else does not see that part.
      list<IntegrationEntry>(`/tenants/${tenantId}/integrations?projectId=${projectId}`),
    ]);
    const packages = await Promise.all((campaigns ?? []).map((campaign) => list<WorkPackageStatus>(`${base}/coordination/campaigns/${campaign.id}/packages`)));
    if (turn !== asked.current) return;
    setLoaded({ pointers, campaigns, packages: packages.flatMap((entry) => entry ?? []), changeSets, queue, findings, merges, references: references ?? [], integrations: integrations ?? [] });
  }, [base, tenantId, projectId]);

  useEffect(() => {
    asked.current += 1;
    setLoaded(null);
    setConnections(null);
    setWatching(null);
    if (ready) void load();
  }, [ready, load]);

  // The parts above grow while the page loads, so a link to one of them is followed once everything is there.
  const there = loaded !== null;
  useEffect(() => {
    if (!there || !hash) return;
    const id = hash.slice(1);
    // A link to a whole tab stays at the top, where the tabs are.
    if (SOURCE_CONTROL_TABS.some((tab) => tab.id === id)) return;
    // A link to one piece of work still leads to the right part when that piece is not listed.
    const place = document.getElementById(id) ?? (/^(item|package)-/.test(id) ? document.getElementById('work') : null);
    place?.scrollIntoView?.({ block: 'start' });
  }, [there, hash]);

  const rows = loaded ? workRows(loaded.packages, withoutDoubles(loaded.changeSets ?? []), workItems, new Set((loaded.merges ?? []).map((pull) => pull.workPackageId))) : [];
  const flows = rows.map((row) => workFlow(row, loaded?.queue ?? [], loaded?.merges ?? [], loaded?.findings ?? [], workItems));
  const others = withoutWork(rows, loaded?.queue ?? [], loaded?.findings ?? []);
  const unread = loaded ? ([['the reported commits', loaded.changeSets], ['the requests to integrate', loaded.queue], ['what was noticed about pushes', loaded.findings], ['what pull requests wait for', loaded.merges]] as const)
    .filter(([, list]) => list === null).map(([name]) => name) : [];
  // A new project starts with its repositories. Later, the work is what people come for.
  const tab = tabOf(hash) ?? (loaded && loaded.pointers !== null && loaded.pointers.length === 0 && rows.length === 0 ? 'repositories' : 'work');
  const proposed = (loaded?.pointers ?? []).filter((pointer) => pointer.state === 'Proposed').length;
  const waiting = flows.filter((flow) => flow.group === 'you').length + others.queue.filter((item) => !isDecided(item.status)).length;

  return (
    <div className="space-y-6">
      <header>
        <h2 className="font-display text-3xl font-bold tracking-tight">Source control</h2>
        <p className="mt-2 max-w-3xl text-sm leading-relaxed text-[var(--muted)]">
          The way of each piece of work from an agent’s push to a merge on GitHub. The code itself stays on GitHub, and DevWeave merges nothing.
        </p>
        <nav className="mt-4 flex flex-wrap gap-2" aria-label="Source control">
          {SOURCE_CONTROL_TABS.map(({ id, label }) => {
            const count = id === 'work' ? waiting : id === 'repositories' ? proposed : 0;
            return (
              <Link key={id} to={`/source-control#${id}`} aria-current={id === tab ? 'page' : undefined}
                className={`rounded-full border px-4 py-2 text-sm font-semibold ${id === tab ? 'border-[var(--signal)] bg-[var(--signal)] text-white' : 'border-[var(--line)] bg-white text-[var(--ink-soft)] hover:bg-[var(--mist)]'}`}>
                {label}
                {count > 0 ? <span className="ml-2 rounded-full bg-amber-700 px-2 py-0.5 text-[11px] font-bold leading-none text-white">{count}<span className="sr-only"> waiting for a person</span></span> : null}
              </Link>
            );
          })}
        </nav>
      </header>

      {!ready ? (
        <p className="panel rounded-2xl px-5 py-8 text-sm text-[var(--muted)]">{connection === 'checking' ? 'Loading…' : 'Sign in and choose a project to see its source control.'}</p>
      ) : !loaded ? (
        <p className="panel rounded-2xl px-5 py-8 text-sm text-[var(--muted)]" role="status">Loading…</p>
      ) : (
        <>
          {/* All three stay on the page: the repositories tell the others what is connected, and what was typed is not lost. */}
          <div id="work" hidden={tab !== 'work'} className="scroll-mt-4">
            <WorkBoard flows={flows} others={others} unread={unread} connected={connections ? connections.length > 0 : gitHub.connected} watching={watching} hash={hash} base={base} nameOf={nameOf} onChanged={load} />
          </div>
          <div hidden={tab !== 'repositories'} className="space-y-6">
            <div id="setup" className="scroll-mt-4"><SetupSection pointers={loaded.pointers} connections={connections} workItems={workItems} /></div>
            <div id="repositories" className="scroll-mt-4">
              <RepositoriesSection pointers={loaded.pointers} campaigns={loaded.campaigns ?? []} references={loaded.references} integrations={loaded.integrations} base={base} nameOf={nameOf} onChanged={load} onConnections={setConnections} />
            </div>
            <div id="pins" className="scroll-mt-4"><PinsSection campaigns={loaded.campaigns} /></div>
          </div>
          <div id="controls" hidden={tab !== 'controls'} className="scroll-mt-4"><ControlsSection base={base} connections={connections} nameOf={nameOf} onWatching={setWatching} /></div>
        </>
      )}
    </div>
  );
}
