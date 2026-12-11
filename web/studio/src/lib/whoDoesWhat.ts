import { isOnline, presenceWords } from './presence';
import type { HistoryEntry, Lease, Runtime, WorkItem, WorkPackageStatus } from './types';
import { durationWords, whenWords } from './workStatus';

/**
 * Puts together who is doing what from what DevWeave was told: claimed work, files in hand, reports and the history. Nothing is
 * guessed. An agent that says nothing is shown with the last thing it said and how long ago that was.
 */

/** In the order a person wants to see them. */
export type LiveState = 'stuck' | 'waiting' | 'late' | 'quiet' | 'working' | 'free' | 'stopped' | 'away';

export const LIVE_STATES: Record<LiveState, { word: string; tone: 'bad' | 'wait' | 'ok' | 'calm' }> = {
  stuck: { word: 'Stuck', tone: 'bad' },
  waiting: { word: 'Waiting', tone: 'wait' },
  late: { word: 'Late', tone: 'wait' },
  quiet: { word: 'Quiet', tone: 'wait' },
  working: { word: 'Working', tone: 'ok' },
  free: { word: 'Free', tone: 'calm' },
  stopped: { word: 'Stopped', tone: 'calm' },
  away: { word: 'Away', tone: 'calm' },
};
const ORDER = Object.keys(LIVE_STATES) as LiveState[];

/** A piece of work somebody has in hand now. */
export interface LiveJob {
  id: string;
  title: string;
  state: 'stuck' | 'waiting' | 'late' | 'quiet' | 'working';
  /** Why it is stuck, waiting, late or quiet. */
  why: string | null;
  from: number;
  /** When it should be finished, or until when the files are held. Null when nobody said. */
  until: number | null;
  untilWords: string | null;
  files: string | null;
  /** The plan version it is built for. */
  version: string | null;
  /** Something its agent was asked to check. */
  note: string | null;
  to: string;
}

/** Something that was in hand before and is not any more. */
export interface LivePast {
  id: string;
  title: string;
  from: number;
  until: number;
  ended: 'done' | 'stuck' | 'given up' | 'let go';
}

export interface LiveActor {
  id: string;
  name: string;
  byAgent: boolean;
  state: LiveState;
  /** "Online", "Last seen 2 hours ago". Null for people, who do not connect. */
  presence: string | null;
  jobs: LiveJob[];
  past: LivePast[];
  latest: HistoryEntry | null;
}

export interface LiveFacts {
  runtimes: Runtime[];
  /** Agents an Owner or Admin stopped. */
  stopped: ReadonlySet<string>;
  leases: Lease[];
  packages: WorkPackageStatus[];
  workItems: WorkItem[];
  history: HistoryEntry[];
  nameOf: (id?: string | null) => string;
}

const STARTS = new Set(['work.reported.inprogress', 'lease.taken']);
const ENDS: Record<string, LivePast['ended']> = {
  'work.reported.completed': 'done',
  'work.reported.blocked': 'stuck',
  'work.reported.failed': 'given up',
  'work.reported.notstarted': 'let go',
  'lease.released': 'let go',
};

/** How long an agent that has nothing in hand and is not online still gets a row. */
const AWAY_ROW_MS = 24 * 60 * 60_000;
/** Building something can take a while without a word. After this long nobody can say that it is still going on. */
const QUIET_MS = 30 * 60_000;
const at = (value?: string | null) => {
  const time = new Date(value ?? '').getTime();
  return Number.isNaN(time) ? null : time;
};

export function whoDoesWhat(facts: LiveFacts, now = Date.now()): LiveActor[] {
  const { runtimes, stopped, leases, packages, workItems, history, nameOf } = facts;
  const packageById = new Map(packages.map((work) => [work.id, work]));
  const holderOf = new Map(runtimes.map((runtime) => [runtime.id, runtime.principalId]));
  const jobs = new Map<string, LiveJob[]>();
  const add = (who: string, job: LiveJob) => jobs.set(who, [...(jobs.get(who) ?? []), job]);
  const told = readHistory(history);
  const startedAt = (who: string, subject: string) => told.open.get(`${who} ${subject}`) ?? told.stuck.get(`${who} ${subject}`) ?? null;

  for (const item of workItems) {
    const who = item.claim?.holderId ?? item.reportedBy;
    if (!who || (item.reportedState !== 'InProgress' && item.reportedState !== 'Blocked')) continue;
    const subject = `${item.key} ${item.title}`;
    const held = leases.filter((lease) => holderOf.get(lease.runtimeId) === who && packageById.get(lease.workPackageId)?.workItemIds?.includes(item.id));
    const work = held[0] ? packageById.get(held[0].workPackageId) : undefined;
    const late = item.claim?.state === 'Overdue' || item.claim?.state === 'Stale' || item.claim?.state === 'NeedsAttention';
    const stuck = item.reportedState === 'Blocked';
    const waits = !stuck && work ? waitsFor(work) : null;
    add(who, {
      id: item.id,
      title: item.title,
      state: stuck ? 'stuck' : waits ? 'waiting' : late ? 'late' : 'working',
      why: stuck
        ? history.find((entry) => entry.action === 'work.reported.blocked' && entry.subject === subject)?.detail ?? null
        : waits ?? (late ? `${durationWords(item.claim?.overdueMinutes ?? item.claim?.idleMinutes ?? 0)} past the promised time` : null),
      from: startedAt(who, subject) ?? at(held[0]?.createdAt) ?? at(item.updatedAt) ?? now,
      until: at(item.claim?.expectedFinishBy),
      untilWords: item.claim?.expectedFinishBy ? `Expects to finish ${whenWords(item.claim.expectedFinishBy, new Date(now))}` : null,
      files: held.map((lease) => lease.resourceScope).join(', ') || null,
      version: work?.version ?? null,
      note: work?.planNote ?? null,
      to: `/work?item=${item.id}`,
    });
  }

  for (const lease of leases) {
    const who = holderOf.get(lease.runtimeId);
    if (!who) continue;
    const work = packageById.get(lease.workPackageId);
    // The same work can be claimed on the Work list and held as files. It is one job.
    if (work?.workItemIds?.some((id) => jobs.get(who)?.some((job) => job.id === id))) continue;
    const same = jobs.get(who)?.find((job) => job.id === lease.workPackageId);
    if (same) {
      same.files = [same.files, lease.resourceScope].filter(Boolean).join(', ');
      continue;
    }
    const report = work?.latestWorkthrough;
    const stuck = report?.kind === 'Blocked' && (at(report.recordedAt) ?? 0) >= (at(lease.createdAt) ?? 0);
    const waits = !stuck && work ? waitsFor(work) : null;
    add(who, {
      id: lease.workPackageId,
      title: work?.objective ?? 'Work of another campaign',
      state: stuck ? 'stuck' : waits ? 'waiting' : 'working',
      why: stuck ? report?.blockedReason ?? report?.outcome ?? null : waits,
      from: at(lease.createdAt) ?? now,
      until: at(lease.expiresAt),
      untilWords: `Holds its files until ${whenWords(lease.expiresAt, new Date(now))}`,
      files: lease.resourceScope,
      version: work?.version ?? null,
      note: work?.planNote ?? null,
      to: '/coordination',
    });
  }

  const agents = new Map<string, Runtime[]>();
  for (const runtime of runtimes) agents.set(runtime.principalId, [...(agents.get(runtime.principalId) ?? []), runtime]);
  const recent = [...agents].filter(([, own]) => own.some((runtime) => runtime.status === 'Connected' && now - (at(runtime.lastHeartbeatAt ?? runtime.createdAt) ?? 0) < AWAY_ROW_MS)).map(([id]) => id);
  const seen = history.filter((entry) => STARTS.has(entry.action) || entry.action in ENDS).map((entry) => entry.actorId);

  return [...new Set([...jobs.keys(), ...recent, ...stopped, ...seen])]
    .map((id): LiveActor => {
      const own = agents.get(id) ?? [];
      const latest = history.find((entry) => entry.actorId === id) ?? null;
      const label = nameOf(id);
      const heard = Math.max(0, ...own.map((runtime) => at(runtime.lastHeartbeatAt ?? runtime.createdAt) ?? 0), at(latest?.at) ?? 0);
      const silent = own.length > 0 && now - heard >= QUIET_MS;
      const inHand = (jobs.get(id) ?? [])
        .map((job): LiveJob => (silent && job.state === 'working' ? { ...job, state: 'quiet', why: `Nothing heard from it for ${durationWords((now - heard) / 60_000)}` } : job))
        .sort((left, right) => ORDER.indexOf(left.state) - ORDER.indexOf(right.state));
      const online = own.some((runtime) => isOnline(runtime, now));
      const newest = own.filter((runtime) => runtime.status === 'Connected').sort((left, right) => (at(right.lastHeartbeatAt) ?? 0) - (at(left.lastHeartbeatAt) ?? 0))[0];
      return {
        id,
        // The history knows people by name. The list of members only knows their role.
        name: label === 'You' || label.endsWith(' (agent)') ? label.replace(/ \(agent\)$/, '') : latest?.actor ?? label,
        byAgent: own.length > 0 || stopped.has(id) || latest?.byAgent === true || label.endsWith(' (agent)'),
        state: stopped.has(id) ? 'stopped' : inHand[0]?.state ?? (online ? 'free' : 'away'),
        presence: newest ? presenceWords(newest, now) : own.length > 0 ? 'Disconnected' : null,
        jobs: inHand,
        past: told.past.filter((bar) => bar.who === id && !(bar.ended === 'stuck' && inHand.some((job) => job.state === 'stuck' && job.title === bar.title))),
        latest,
      };
    })
    .sort((left, right) => ORDER.indexOf(left.state) - ORDER.indexOf(right.state) || left.name.localeCompare(right.name));
}

/** Why an agent cannot go on with work it holds, in words for people. */
function waitsFor(work: WorkPackageStatus): string | null {
  if (work.canProgress !== false) return null;
  const reason = work.blockedReason ?? '';
  if (reason.includes('confirm_design_read')) return 'What it builds changed. It reads the new text first.';
  return reason ? reason.charAt(0).toUpperCase() + reason.slice(1) : 'It cannot go on at the moment.';
}

/**
 * Reads the steps in the order they happened and pairs each start with the step that ended it. An agent that reports progress starts
 * nothing new, though it is recorded the same way.
 */
function readHistory(history: HistoryEntry[]) {
  const past: (LivePast & { who: string })[] = [];
  const open = new Map<string, number>();
  /** When somebody who is stuck began. The work is still in their hands. */
  const stuck = new Map<string, number>();
  const progress = new Set<string>();
  for (const entry of [...history].sort((left, right) => left.at.localeCompare(right.at))) {
    const time = at(entry.at);
    if (time === null || !entry.subject) continue;
    const key = `${entry.actorId} ${entry.subject}`;
    const ended = ENDS[entry.action];
    if (STARTS.has(entry.action)) {
      if (open.has(key)) progress.add(entry.id);
      else open.set(key, time);
    } else if (ended) {
      // A start from before the oldest step that was read is not known, so the end is shown as a moment.
      past.push({ who: entry.actorId, id: entry.id, title: entry.subject.replace(/^[A-Z]+-\d+ /, ''), from: open.get(key) ?? time, until: time, ended });
      if (ended === 'stuck') stuck.set(key, open.get(key) ?? time);
      else stuck.delete(key);
      open.delete(key);
    }
  }
  return { past, open, stuck, progress };
}

/** The steps that only say that somebody is still on it. */
export const progressSteps = (history: HistoryEntry[]): ReadonlySet<string> => readHistory(history).progress;

/** Puts bars that overlap in time below each other. */
export function inLanes<T extends { from: number; until: number }>(bars: T[]): { bar: T; lane: number }[] {
  const ends: number[] = [];
  return [...bars].sort((left, right) => left.from - right.from).map((bar) => {
    const free = ends.findIndex((end) => end <= bar.from);
    const lane = free === -1 ? ends.length : free;
    ends[lane] = bar.until;
    return { bar, lane };
  });
}
