import { useEffect, useState } from 'react';
import { Link } from 'react-router-dom';
import { ProgressCard } from '../components/areas/ProgressCard';
import { WaitingList } from '../components/areas/WaitingList';
import { WorkingCard } from '../components/areas/WorkingCard';
import { OpenStandardsCard } from '../components/areas/OpenStandardsCard';
import { PlanPictures } from '../components/areas/PlanPictures';
import { PlanVersionStatusCard } from '../components/PlanVersionStatusCard';
import { SpecStatusCard } from '../components/SpecStatusCard';
import { apiFetch } from '../lib/api';
import { areaById, type AreaId } from '../lib/areas';
import { groupPointers } from '../lib/sourceControl';
import type { CodebaseTarget, ConnectedRepository } from '../lib/types';
import { useLiveSnapshot } from '../lib/useLiveSnapshot';
import { usePlanCoverage } from '../lib/usePlanCoverage';
import { whenWords } from '../lib/workStatus';
import { useWorkspace } from '../workspace/WorkspaceContext';

/** The front page of an area: its question, what waits there, how it stands, and where to go for more. */
export function AreaPage({ area: id }: { area: Exclude<AreaId, 'today'> }) {
  const { live, project, managesWorkspace } = useWorkspace();
  const area = areaById(id);
  const pages = area.pages.filter((page) => !page.managers || managesWorkspace);
  return (
    <div className="space-y-6">
      <header>
        <h2 className="font-display text-3xl font-bold tracking-tight">{area.label}</h2>
        <p className="mt-1 text-sm text-[var(--muted)]">{area.question}</p>
      </header>
      {id === 'monitor' && live && project ? <HowItGoes /> : <WaitingList area={id} />}
      {live && project ? (
        id === 'design' ? <><PlanPictures pages={pages} /><OpenStandardsCard /><div className="grid items-start gap-6 lg:grid-cols-2"><PlanVersionStatusCard /><SpecStatusCard /></div></>
          : id === 'setup' ? <Connections />
          : null
      ) : null}
      <nav aria-label={`Pages of ${area.label}`}>
        <ul className="grid gap-3 sm:grid-cols-2 xl:grid-cols-3">
          {pages.filter((page) => !page.picture || !live || !project).map((page) => (
            <li key={page.to}>
              <Link className="panel block h-full rounded-2xl px-5 py-4 text-sm transition hover:bg-teal-50/60" to={page.to}>
                <span className="block text-base font-semibold text-[var(--signal)]">{page.label}</span>
                <span className="mt-1 block text-[var(--muted)]">{page.says}</span>
              </Link>
            </li>
          ))}
        </ul>
      </nav>
    </div>
  );
}

function HowItGoes() {
  const { project, milestones } = useWorkspace();
  const { snapshot } = useLiveSnapshot({ pollMs: 30_000 });
  const coverage = usePlanCoverage(project?.id);
  return (
    <div className="grid items-start gap-6 xl:grid-cols-[minmax(0,3fr)_minmax(0,2fr)]">
      <WaitingList area="monitor" history={snapshot?.history} />
      <div className="space-y-6">
        <WorkingCard snapshot={snapshot} />
        <ProgressCard workItems={snapshot?.workItems ?? null} milestones={milestones} coverage={coverage?.find((row) => row.projectId === project?.id) ?? null} now={new Date(snapshot?.at ?? Date.now())} />
      </div>
    </div>
  );
}

/** Where the code is, and whether GitHub tells about it. */
function Connections() {
  const { tenantId, project } = useWorkspace();
  const projectId = project?.id;
  const [known, setKnown] = useState<{ repositories: number; connected: ConnectedRepository[] } | null>(null);

  useEffect(() => {
    setKnown(null);
    if (!tenantId || !projectId) return;
    let cancelled = false;
    const base = `/tenants/${tenantId}/projects/${projectId}`;
    Promise.all([apiFetch<CodebaseTarget[]>(`${base}/coordination/codebase-targets`), apiFetch<ConnectedRepository[]>(`${base}/repositories`)])
      .then(([targets, connected]) => {
        if (!cancelled && Array.isArray(targets) && Array.isArray(connected)) setKnown({ repositories: groupPointers(targets).length, connected });
      })
      .catch(() => undefined);
    return () => {
      cancelled = true;
    };
  }, [tenantId, projectId]);

  if (!known) return null;
  const silent = known.connected.filter((entry) => !entry.lastHeardAt);
  const heard = known.connected.filter((entry) => entry.lastHeardAt);
  const link = (text: string, to: string) => <Link className="font-semibold text-[var(--signal)] hover:underline" to={to}>{text}</Link>;
  return (
    <section aria-labelledby="connections-title" className="panel rounded-2xl px-5 py-5 text-sm">
      <h2 id="connections-title" className="font-display text-lg font-bold">Code and GitHub</h2>
      <ul className="mt-3 space-y-1.5">
        <li>{known.repositories === 0 ? <>No repository yet. {link('Say where the code is', '/source-control#repositories')}.</> : `${known.repositories} ${known.repositories === 1 ? 'repository' : 'repositories'} that campaigns can start from.`}</li>
        {known.connected.length === 0 ? <li className="text-amber-900">GitHub is not connected, so DevWeave sees no pull requests. {link('Connect it', '/source-control#github')}.</li> : null}
        {heard.map((entry) => <li key={entry.id} className="break-words">{entry.repository} is connected. GitHub last wrote {whenWords(entry.lastHeardAt)}.</li>)}
        {silent.map((entry) => <li key={entry.id} className="break-words text-amber-900">{entry.repository} is connected, but GitHub has not written yet. {link('See what is missing', '/source-control#setup')}.</li>)}
      </ul>
    </section>
  );
}
