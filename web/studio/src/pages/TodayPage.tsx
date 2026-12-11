import { useEffect, useState } from 'react';
import { Link } from 'react-router-dom';
import { ProgressCard } from '../components/areas/ProgressCard';
import { OpenStandardsCard } from '../components/areas/OpenStandardsCard';
import { SinceCard } from '../components/areas/SinceCard';
import { WaitingList } from '../components/areas/WaitingList';
import { WorkingCard } from '../components/areas/WorkingCard';
import { GettingStarted } from '../components/GettingStarted';
import { PlanCoverageLine } from '../components/PlanCoverageLine';
import { areaById } from '../lib/areas';
import { lastVisit } from '../lib/progress';
import { useLiveSnapshot } from '../lib/useLiveSnapshot';
import { usePlanCoverage } from '../lib/usePlanCoverage';
import { useWorkspace } from '../workspace/WorkspaceContext';

const POLL_MS = 30_000;

/** The first page: what waits for the reader, whether the work goes as planned, who works on it, and what happened meanwhile. */
export function TodayPage() {
  const { project, projects, setProjectId, live, connection, knowledge, milestones } = useWorkspace();
  const projectId = project?.id;
  const { snapshot, problem } = useLiveSnapshot({ pollMs: POLL_MS });
  const coverage = usePlanCoverage(projectId);
  const [since, setSince] = useState<number | null>(null);
  const others = projects.filter((entry) => entry.id !== projectId);
  const isNew = snapshot !== null && knowledge.length === 0 && snapshot.workItems.length === 0;

  useEffect(() => {
    setSince(live && projectId ? lastVisit(projectId) : null);
  }, [live, projectId]);

  return (
    <div className="space-y-6">
      <header>
        <h2 className="font-display text-3xl font-bold tracking-tight">Today</h2>
        <p className="mt-1 text-sm text-[var(--muted)]">{areaById('today').question}</p>
        {problem ? <p role="alert" className="mt-3 text-sm text-amber-900">{problem}</p> : null}
      </header>

      {!live || !project ? (
        connection === 'checking' ? <p className="panel rounded-2xl px-5 py-8 text-sm text-[var(--muted)]" role="status">Loading…</p>
          : <><p className="panel rounded-2xl px-5 py-8 text-sm text-[var(--muted)]">There is no application yet. <Link className="font-semibold text-[var(--signal)] hover:underline" to="/apps#new-application">Create the first one</Link>.</p><GettingStarted /></>
      ) : isNew ? (
        // Nothing to follow yet: what comes next is the way to the first plan.
        <><GettingStarted /><WaitingList /></>
      ) : (
        <>
          <div className="grid items-start gap-6 xl:grid-cols-[minmax(0,3fr)_minmax(0,2fr)]">
            <WaitingList history={snapshot?.history} />
            <div className="space-y-6">
              <ProgressCard workItems={snapshot?.workItems ?? null} milestones={milestones} coverage={coverage?.find((row) => row.projectId === projectId) ?? null} now={new Date(snapshot?.at ?? Date.now())} />
              <WorkingCard snapshot={snapshot} />
              <OpenStandardsCard />
            </div>
          </div>
          <SinceCard snapshot={snapshot} since={since} />
          <GettingStarted />
        </>
      )}

      {live && others.length > 0 ? (
        <section aria-labelledby="others-title" className="panel rounded-2xl px-5 py-5 text-sm">
          <h2 id="others-title" className="font-display text-lg font-bold">Your other applications</h2>
          <ul className="mt-3 divide-y divide-[var(--line)]">
            {others.map((entry) => {
              const plan = coverage?.find((row) => row.projectId === entry.id);
              return (
                <li key={entry.id} className="flex flex-wrap items-center justify-between gap-3 py-3">
                  <div className="min-w-0">
                    <p className="break-words font-semibold">{entry.name}</p>
                    {plan ? <PlanCoverageLine coverage={plan} onOpen={() => setProjectId(entry.id)} /> : null}
                  </div>
                  <button type="button" className="btn btn-ghost text-xs" onClick={() => { setProjectId(entry.id); window.scrollTo(0, 0); }}>Look at this one</button>
                </li>
              );
            })}
          </ul>
        </section>
      ) : null}
    </div>
  );
}
