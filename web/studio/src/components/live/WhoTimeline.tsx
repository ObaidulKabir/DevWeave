import { inLanes, LIVE_STATES, type LiveActor, type LiveJob, type LivePast } from '../../lib/whoDoesWhat';

const HOUR = 60 * 60_000;
/** The present is drawn here, so that there is room for what is expected next. */
const NOW_AT = 60;
const LANE_PX = 42;

const BAR: Record<'bad' | 'wait' | 'ok' | 'calm', string> = {
  bad: 'bg-rose-100 text-rose-900',
  wait: 'bg-amber-100 text-amber-900',
  ok: 'bg-emerald-100 text-emerald-900',
  calm: 'bg-slate-100 text-slate-700',
};
const DOT: Record<'bad' | 'wait' | 'ok' | 'calm', string> = { bad: 'bg-rose-500', wait: 'bg-amber-500', ok: 'bg-emerald-500', calm: 'bg-slate-400' };

interface Bar {
  id: string;
  from: number;
  until: number;
  title: string;
  small: string;
  tone: keyof typeof BAR;
}

/** One row for each agent or person: what they did, what they have in hand, and until when. */
export function WhoTimeline({ actors, chosen, onChoose, hours, now }: {
  actors: LiveActor[];
  chosen: string | null;
  onChoose: (id: string) => void;
  /** How far back it shows. */
  hours: number;
  now: number;
}) {
  const start = now - hours * HOUR;
  const end = now + (hours * HOUR * (100 - NOW_AT)) / NOW_AT;
  const place = (time: number) => ((Math.min(Math.max(time, start), end) - start) / (end - start)) * 100;
  const clock = (time: number) => new Date(time).toLocaleTimeString(undefined, { hour: '2-digit', minute: '2-digit' });

  return (
    <div>
      <div aria-hidden="true" className="hidden grid-cols-[11rem_minmax(0,1fr)] gap-3 px-5 pt-4 text-xs text-[var(--muted)] md:grid">
        <span>Who</span>
        <div className="relative h-5">
          <span className="absolute left-0">{clock(start)}</span>
          <span className="absolute -translate-x-1/2" style={{ left: `${NOW_AT / 2}%` }}>{clock((start + now) / 2)}</span>
          <span className="absolute -translate-x-1/2 font-semibold text-[var(--ink)]" style={{ left: `${NOW_AT}%` }}>now</span>
          <span className="absolute right-0">{clock(end)}</span>
        </div>
      </div>
      <ul className="divide-y divide-[var(--line)]">
        {actors.map((actor) => {
          const bars = [
            ...actor.past.filter((bar) => bar.until >= start).map((bar) => pastBar(bar)),
            ...actor.jobs.map((job) => jobBar(job, now)),
          ];
          const lanes = inLanes(bars);
          const rows = Math.max(1, ...lanes.map(({ lane }) => lane + 1));
          const state = LIVE_STATES[actor.state];
          const job = actor.jobs[0];
          return (
            <li key={actor.id}>
              <button
                type="button"
                aria-pressed={actor.id === chosen}
                className={`grid w-full gap-3 px-5 py-3 text-left transition md:grid-cols-[11rem_minmax(0,1fr)] ${actor.id === chosen ? 'bg-teal-50/70' : 'hover:bg-white/70'}`}
                onClick={() => onChoose(actor.id)}
              >
                <span className="min-w-0">
                  <span className="block truncate text-sm font-semibold">
                    {actor.name}
                    {actor.byAgent ? null : <span className="ml-1 font-normal text-[var(--muted)]">(person)</span>}
                  </span>
                  <span className="mt-0.5 flex items-center gap-1.5 text-xs">
                    <span aria-hidden="true" className={`h-2 w-2 shrink-0 rounded-full ${DOT[state.tone]}`} />
                    <span className="font-semibold">{state.word}</span>
                    {actor.presence && actor.presence !== 'Online' ? <span className="truncate text-[var(--muted)]">{actor.presence}</span> : null}
                  </span>
                </span>

                {/* On a phone there is no room for a timeline: the work itself is what counts. */}
                <span className="min-w-0 text-sm md:sr-only">
                  {job ? (
                    <>
                      <span className="break-words">{job.title}</span>
                      {actor.jobs.length > 1 ? <span className="text-[var(--muted)]"> and {actor.jobs.length - 1} more</span> : null}
                      <span className="mt-0.5 block text-xs text-[var(--muted)]">{job.why ?? job.untilWords}</span>
                    </>
                  ) : (
                    <span className="text-[var(--muted)]">No work in hand</span>
                  )}
                </span>

                <span aria-hidden="true" className="relative hidden md:block" style={{ height: rows * LANE_PX - 4 }}>
                  <span className="absolute -inset-y-3 border-l-2 border-[var(--ink)]/30" style={{ left: `${NOW_AT}%` }} />
                  {lanes.map(({ bar, lane }) => {
                    const left = place(bar.from);
                    const width = Math.max(place(bar.until) - left, 1.2);
                    return (
                      <span
                        key={bar.id}
                        title={`${bar.title}${bar.small ? `: ${bar.small}` : ''}`}
                        className={`absolute block overflow-hidden rounded-md text-xs leading-4 ${width > 6 ? 'px-2 py-0.5' : ''} ${BAR[bar.tone]} ${bar.until > end ? 'rounded-r-none border-r-2 border-dashed border-current' : ''} ${bar.from < start ? 'rounded-l-none' : ''}`}
                        style={{ left: `${left}%`, width: `${Math.min(width, 100 - left)}%`, top: lane * LANE_PX, height: LANE_PX - 4 }}
                      >
                        {width > 6 ? (
                          <>
                            <span className="block truncate font-semibold">{bar.title}</span>
                            <span className="block truncate">{bar.small}</span>
                          </>
                        ) : null}
                      </span>
                    );
                  })}
                </span>
              </button>
            </li>
          );
        })}
      </ul>
    </div>
  );
}

const pastBar = (bar: LivePast): Bar => ({ id: bar.id, from: bar.from, until: bar.until, title: bar.title, small: bar.ended, tone: 'calm' });

const jobBar = (job: LiveJob, now: number): Bar => ({
  id: job.id,
  from: Math.min(job.from, now),
  // It is in hand at least until now, also when the promised time has passed.
  until: Math.max(job.until ?? now, now),
  title: job.title,
  small: job.why ?? job.files ?? '',
  tone: LIVE_STATES[job.state].tone,
});
