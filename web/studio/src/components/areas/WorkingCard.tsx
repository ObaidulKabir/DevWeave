import { Link } from 'react-router-dom';
import type { LiveSnapshot } from '../../lib/useLiveSnapshot';
import { usePrincipalLabels } from '../../lib/usePrincipalLabels';
import { LIVE_STATES, whoDoesWhat } from '../../lib/whoDoesWhat';

const DOT = { bad: 'bg-rose-500', wait: 'bg-amber-500', ok: 'bg-emerald-500', calm: 'bg-slate-400' } as const;
const SHOWN = 6;

/** Who has what in hand, in one line each. Live shows it on a timeline. */
export function WorkingCard({ snapshot }: { snapshot: LiveSnapshot | null }) {
  const nameOf = usePrincipalLabels();
  const actors = snapshot ? whoDoesWhat({ ...snapshot, nameOf }, snapshot.at) : [];
  return (
    <section aria-labelledby="working-title" className="panel rounded-2xl px-5 py-5 text-sm">
      <div className="flex flex-wrap items-baseline justify-between gap-2">
        <h2 id="working-title" className="font-display text-lg font-bold">Who is doing what</h2>
        <Link className="font-semibold text-[var(--signal)] hover:underline" to="/live">See it live →</Link>
      </div>
      {!snapshot ? <p className="mt-3 text-[var(--muted)]" role="status">Looking…</p>
        : actors.length === 0 ? <p className="mt-3 text-[var(--muted)]">Nobody is working on this application yet.</p>
        : (
          <ul className="mt-3 space-y-2.5">
            {actors.slice(0, SHOWN).map((actor) => {
              const job = actor.jobs[0];
              const state = LIVE_STATES[actor.state];
              return (
                <li key={actor.id} className="flex items-start gap-2.5">
                  <span aria-hidden="true" className={`mt-1.5 h-2 w-2 shrink-0 rounded-full ${DOT[state.tone]}`} />
                  <p className="min-w-0 break-words">
                    <strong>{actor.name.split('@')[0]}</strong> <span className="text-[var(--muted)]">{state.word.toLowerCase()}</span>
                    {job ? <>: {job.title}{actor.jobs.length > 1 ? ` and ${actor.jobs.length - 1} more` : ''}</> : null}
                    {job?.why ? <span className="block text-[var(--muted)]">{job.why}</span> : null}
                  </p>
                </li>
              );
            })}
          </ul>
        )}
      {actors.length > SHOWN ? <p className="mt-2 text-xs text-[var(--muted)]">and {actors.length - SHOWN} more</p> : null}
    </section>
  );
}
