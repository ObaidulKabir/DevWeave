import { Link } from 'react-router-dom';
import { historyDetail, historyWords } from '../../lib/history';
import { summarize } from '../../lib/progress';
import { STEPS, type LiveSnapshot } from '../../lib/useLiveSnapshot';
import { progressSteps } from '../../lib/whoDoesWhat';
import { whenWords } from '../../lib/workStatus';

const DAY_MS = 24 * 60 * 60_000;
const SHOWN = 4;

/** What happened since the reader was last here, or in the last day when that is not known. */
export function SinceCard({ snapshot, since }: { snapshot: LiveSnapshot | null; since: number | null }) {
  const now = snapshot?.at ?? Date.now();
  const from = since ?? now - DAY_MS;
  const history = snapshot?.history ?? [];
  const onlyProgress = progressSteps(history);
  const steps = history.filter((step) => new Date(step.at).getTime() > from);
  const words = summarize(steps, onlyProgress);
  const telling = steps.filter((step) => !onlyProgress.has(step.id)).slice(0, SHOWN);
  // Only so many steps are read. When all of them are newer, there were more.
  const atLeast = steps.length >= STEPS;

  return (
    <section aria-labelledby="since-title" className="panel rounded-2xl px-5 py-5 text-sm">
      <div className="flex flex-wrap items-baseline justify-between gap-2">
        <h2 id="since-title" className="font-display text-lg font-bold">{since === null ? 'In the last day' : 'Since you were here'}</h2>
        <Link className="font-semibold text-[var(--signal)] hover:underline" to="/activity">See all →</Link>
      </div>
      {since === null ? null : <p className="mt-0.5 text-xs text-[var(--muted)]">You last looked {whenWords(new Date(since).toISOString(), new Date(now))}.</p>}
      {!snapshot ? <p className="mt-3 text-[var(--muted)]" role="status">Looking…</p>
        : steps.length === 0 ? <p className="mt-3 text-[var(--muted)]">Nothing happened.</p>
        : (
          <>
            {words.length > 0 ? <p className="mt-3 text-base">{atLeast ? 'At least ' : ''}{words.slice(0, 4).join(', ')}.</p> : null}
            <ol className="mt-3 space-y-2">
              {telling.map((step) => {
                const detail = historyDetail(step);
                return (
                  <li key={step.id} className="min-w-0 break-words">
                    <strong>{step.actor.split('@')[0]}</strong> {historyWords(step)}{step.subject ? <strong> {step.subject}</strong> : null}
                    <span className="text-[var(--muted)]">{detail ? ` (${detail})` : ''}, {whenWords(step.at, new Date(now))}</span>
                  </li>
                );
              })}
            </ol>
          </>
        )}
    </section>
  );
}
