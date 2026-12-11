import { Link } from 'react-router-dom';
import { historyDetail, historyWords } from '../../lib/history';
import { LIVE_STATES, type LiveActor } from '../../lib/whoDoesWhat';
import { whenWords } from '../../lib/workStatus';

/** Everything known about what one agent or person has in hand. */
export function WhoDetail({ actor, onlyProgress, now }: { actor: LiveActor; onlyProgress: ReadonlySet<string>; now: number }) {
  const { latest } = actor;
  const said = latest ? historyDetail(latest) : null;
  return (
    <section aria-label={`What ${actor.name} is doing`} className="space-y-4 px-5 py-4 text-sm">
      <div className="flex flex-wrap items-baseline justify-between gap-2">
        <h3 className="font-display text-lg font-bold">{actor.name}</h3>
        <p className="text-[var(--muted)]">{[LIVE_STATES[actor.state].word, actor.presence].filter(Boolean).join(' · ')}</p>
      </div>

      {actor.jobs.length === 0 ? <p className="text-[var(--muted)]">No work in hand.</p> : null}
      {actor.jobs.map((job) => (
        <div key={job.id} className="rounded-xl border border-[var(--line)] bg-white/70 px-4 py-3">
          <div className="flex flex-wrap items-baseline justify-between gap-2">
            <p className="min-w-0 break-words font-semibold">{job.title}</p>
            <Link className="text-xs font-semibold text-[var(--signal)] hover:underline" to={job.to}>{job.to.startsWith('/work') ? 'Open the work' : 'Open Coordination'} →</Link>
          </div>
          {job.why ? <p className={`mt-1 break-words ${job.state === 'stuck' ? 'text-rose-800' : 'text-amber-900'}`}>{LIVE_STATES[job.state].word}: {job.why}</p> : null}
          {job.note ? <p className="mt-1 break-words text-sky-950">It was asked to check it. {job.note}</p> : null}
          <dl className="mt-2 grid grid-cols-[7rem_minmax(0,1fr)] gap-x-3 gap-y-1">
            <Fact name="Started">{whenWords(new Date(job.from).toISOString(), new Date(now))}</Fact>
            <Fact name="Time">{job.untilWords}</Fact>
            <Fact name="Files in hand">{job.files}</Fact>
            <Fact name="Plan version">{job.version}</Fact>
          </dl>
        </div>
      ))}

      {latest ? (
        <p className="break-words text-[var(--muted)]">
          Last step: {onlyProgress.has(latest.id) ? 'still works on' : historyWords(latest)} <span className="text-[var(--ink)]">{latest.subject}</span>
          {said ? `. ${said}` : ''} ({whenWords(latest.at, new Date(now))})
        </p>
      ) : <p className="text-[var(--muted)]">It has not done anything here lately.</p>}
      {actor.byAgent ? <Link className="inline-block font-semibold text-[var(--signal)] hover:underline" to="/agents">Stop it or change what it may do →</Link> : null}
    </section>
  );
}

function Fact({ name, children }: { name: string; children: string | null }) {
  if (!children) return null;
  return (
    <>
      <dt className="text-[var(--muted)]">{name}</dt>
      <dd className="min-w-0 break-words">{children}</dd>
    </>
  );
}
