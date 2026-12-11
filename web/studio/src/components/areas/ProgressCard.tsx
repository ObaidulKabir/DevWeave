import { Link } from 'react-router-dom';
import { versionName } from '../../lib/plan';
import { planProgress } from '../../lib/progress';
import type { Milestone, PlanCoverage, WorkItem } from '../../lib/types';
import { dayWords } from '../../lib/workStatus';

const LINK = 'font-semibold text-[var(--signal)] hover:underline';
const PARTS = [
  { key: 'done', word: 'done', look: 'bg-emerald-500' },
  { key: 'person', word: 'waiting for a person', look: 'bg-amber-400' },
  { key: 'building', word: 'being built', look: 'bg-teal-500' },
  { key: 'toCome', word: 'still to come', look: 'bg-slate-300' },
] as const;

/** How far the work is, compared with the locked plan and its dates. `workItems` is null until they were read. */
export function ProgressCard({ workItems, milestones, coverage, now }: { workItems: WorkItem[] | null; milestones: Milestone[]; coverage: PlanCoverage | null; now: Date }) {
  const progress = planProgress(workItems ?? [], milestones, now);
  const { total, done, overdue } = progress;
  const late = progress.milestones.filter((milestone) => milestone.late);
  const next = progress.milestones.find((milestone) => !milestone.late);
  const outside = coverage?.outside.length ?? 0;
  const good = late.length === 0 && overdue === 0 && outside === 0;

  return (
    <section aria-labelledby="progress-title" className="panel rounded-2xl px-5 py-5 text-sm">
      <div className="flex flex-wrap items-baseline justify-between gap-2">
        <h2 id="progress-title" className="font-display text-lg font-bold">Is it going as planned?</h2>
        {coverage ? <Link className={LINK} to="/plan-versions">{coverage.planVersion > 0 ? `Plan v${versionName(coverage.version, coverage.planVersion)}` : 'No plan is locked yet'}</Link> : null}
      </div>
      {workItems === null ? <p className="mt-3 text-[var(--muted)]" role="status">Looking…</p> : total === 0 ? <p className="mt-3 text-[var(--muted)]">No work is planned yet, so there is nothing to compare.</p> : (
        <>
          <p className="mt-3 text-base"><strong>{done} of {total}</strong> {total === 1 ? 'piece' : 'pieces'} of work {done === 1 ? 'is' : 'are'} done.</p>
          <div aria-hidden="true" className="mt-3 flex h-3 overflow-hidden rounded-full bg-[var(--mist)]">
            {PARTS.map((part) => (progress[part.key] > 0 ? <span key={part.key} className={part.look} style={{ width: `${(progress[part.key] / total) * 100}%` }} /> : null))}
          </div>
          <ul className="mt-3 flex flex-wrap gap-x-5 gap-y-1 text-xs">
            {PARTS.filter((part) => progress[part.key] > 0).map((part) => (
              <li key={part.key} className="flex items-center gap-1.5"><span aria-hidden="true" className={`h-2.5 w-2.5 rounded-full ${part.look}`} /><strong>{progress[part.key]}</strong> {part.word}</li>
            ))}
          </ul>
          <ul className="mt-4 space-y-1">
            {late.map((milestone) => <li key={milestone.id} className="break-words text-amber-900">“{milestone.title}” was due {dayWords(new Date(milestone.dueAt), now)}: {milestone.done} of {milestone.total} done.</li>)}
            {overdue > 0 ? <li className="text-amber-900">{overdue} {overdue === 1 ? 'agent is' : 'agents are'} past the time {overdue === 1 ? 'it' : 'they'} promised.</li> : null}
            {outside > 0 ? <li className="text-amber-900">{outside} {outside === 1 ? 'piece of work that nobody started is' : 'pieces of work that nobody started are'} not in the locked plan. <Link className="font-semibold underline" to="/plan-versions">See which</Link></li> : null}
            {next ? <li className="break-words">Next: “{next.title}”, due {dayWords(new Date(next.dueAt), now)}, {next.done} of {next.total} done.</li> : null}
            {good ? <li className="text-emerald-800">Nothing is late{coverage && coverage.planVersion > 0 ? ', and all work still to start is in the locked plan' : ''}.</li> : null}
          </ul>
        </>
      )}
    </section>
  );
}
