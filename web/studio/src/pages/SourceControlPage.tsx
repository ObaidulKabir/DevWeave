import { useCallback, useEffect, useRef, useState } from 'react';
import { Link, useLocation } from 'react-router-dom';
import { ControlsSection } from '../components/source-control/ControlsSection';
import { FindingsSection } from '../components/source-control/FindingsSection';
import { IntegrationSection } from '../components/source-control/IntegrationSection';
import { PinsSection } from '../components/source-control/PinsSection';
import { RepositoriesSection } from '../components/source-control/RepositoriesSection';
import { SetupSection } from '../components/source-control/SetupSection';
import { WorkSection } from '../components/source-control/WorkSection';
import { apiFetch } from '../lib/api';
import { isDecided, SOURCE_CONTROL_SECTIONS } from '../lib/sourceControl';
import type { Campaign, ChangeSet, CodebaseTarget, ConnectedRepository, IntegrationEntry, IntegrationQueueItem, ProjectReference, SourceControlFinding, WorkPackageStatus } from '../lib/types';
import { useFreshWork } from '../lib/useFreshWork';
import { usePrincipalLabels } from '../lib/usePrincipalLabels';
import { useWorkspace } from '../workspace/WorkspaceContext';

/** A list is null when it could not be read. That is not the same as having nothing in it. */
interface Loaded {
  pointers: CodebaseTarget[] | null;
  campaigns: Campaign[] | null;
  packages: WorkPackageStatus[];
  changeSets: ChangeSet[] | null;
  queue: IntegrationQueueItem[] | null;
  findings: SourceControlFinding[] | null;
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
    const [pointers, campaigns, changeSets, queue, findings, references, integrations] = await Promise.all([
      list<CodebaseTarget>(`${base}/coordination/codebase-targets?includeRetired=true`),
      list<Campaign>(`${base}/coordination/campaigns`),
      list<ChangeSet>(`${base}/coordination/change-sets`),
      list<IntegrationQueueItem>(`${base}/coordination/integration-queue`),
      list<SourceControlFinding>(`${base}/source-control/findings`),
      list<ProjectReference>(`${base}/references`),
      // Only workspace Owners and Admins can read the registry. Everybody else does not see that part.
      list<IntegrationEntry>(`/tenants/${tenantId}/integrations?projectId=${projectId}`),
    ]);
    const packages = await Promise.all((campaigns ?? []).map((campaign) => list<WorkPackageStatus>(`${base}/coordination/campaigns/${campaign.id}/packages`)));
    if (turn !== asked.current) return;
    setLoaded({ pointers, campaigns, packages: packages.flatMap((entry) => entry ?? []), changeSets, queue, findings, references: references ?? [], integrations: integrations ?? [] });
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
    // A link to one piece of work still leads to the right part when that piece is not listed.
    const place = document.getElementById(id) ?? (/^(item|package)-/.test(id) ? document.getElementById('work') : null);
    place?.scrollIntoView?.({ block: 'start' });
  }, [there, hash]);

  const proposed = (loaded?.pointers ?? []).filter((pointer) => pointer.state === 'Proposed').length;
  const waiting = (loaded?.queue ?? []).filter((item) => !isDecided(item.status)).length;

  return (
    <div className="space-y-6">
      <header>
        <h2 className="font-display text-3xl font-bold tracking-tight">Source control</h2>
        <p className="mt-2 max-w-3xl text-sm leading-relaxed text-[var(--muted)]">
          The repositories agents work in, the commits campaigns started from, and what exists on GitHub for each piece of work. The code itself stays on GitHub.
        </p>
        <nav className="mt-4 flex flex-wrap gap-2" aria-label="On this page">
          {SOURCE_CONTROL_SECTIONS.map(([id, label]) => (
            <Link key={id} to={`/source-control#${id}`} className="rounded-full border border-[var(--line)] bg-white px-3 py-1.5 text-sm font-semibold text-[var(--ink-soft)] hover:bg-[var(--mist)]">
              {label}
              {(id === 'integration' ? waiting : id === 'repositories' ? proposed : 0) > 0 ? (
                <span className="ml-2 rounded-full bg-amber-700 px-2 py-0.5 text-[11px] font-bold leading-none text-white">{id === 'integration' ? waiting : proposed}<span className="sr-only"> waiting for a person</span></span>
              ) : null}
            </Link>
          ))}
        </nav>
      </header>

      {!ready ? (
        <p className="panel rounded-2xl px-5 py-8 text-sm text-[var(--muted)]">{connection === 'checking' ? 'Loading…' : 'Sign in and choose a project to see its source control.'}</p>
      ) : !loaded ? (
        <p className="panel rounded-2xl px-5 py-8 text-sm text-[var(--muted)]" role="status">Loading…</p>
      ) : (
        <>
          <div id="repositories" className="scroll-mt-4">
            <RepositoriesSection pointers={loaded.pointers} campaigns={loaded.campaigns ?? []} references={loaded.references} integrations={loaded.integrations} base={base} nameOf={nameOf} onChanged={load} onConnections={setConnections} />
          </div>
          <div id="pins" className="scroll-mt-4"><PinsSection campaigns={loaded.campaigns} /></div>
          <div id="work" className="scroll-mt-4">
            <WorkSection packages={loaded.packages} changeSets={loaded.changeSets} workItems={workItems} connected={connections ? connections.length > 0 : gitHub.connected} nameOf={nameOf} />
          </div>
          <div id="noticed" className="scroll-mt-4"><FindingsSection findings={loaded.findings} watching={watching} nameOf={nameOf} /></div>
          <div id="integration" className="scroll-mt-4"><IntegrationSection queue={loaded.queue} base={base} onChanged={load} /></div>
          <div id="controls" className="scroll-mt-4"><ControlsSection base={base} connections={connections} nameOf={nameOf} onWatching={setWatching} /></div>
          <div id="setup" className="scroll-mt-4"><SetupSection pointers={loaded.pointers} connections={connections} workItems={workItems} /></div>
        </>
      )}
    </div>
  );
}
