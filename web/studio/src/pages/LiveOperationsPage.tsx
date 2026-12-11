import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { Link } from 'react-router-dom';
import { WhoDetail } from '../components/live/WhoDetail';
import { WhoTimeline } from '../components/live/WhoTimeline';
import { EmptyState, Panel } from '../components/Panel';
import { ApiError, apiFetch } from '../lib/api';
import { asChannelList, asMessageList, messagePayloadText, summarizeCoordinationPayload } from '../lib/coordination';
import { historyDetail, historyWords } from '../lib/history';
import { versionName } from '../lib/plan';
import type { AgentStop, Campaign, CoordinationMessage, HistoryEntry, Lease, PlanStatus, Runtime, WorkItem, WorkPackageStatus } from '../lib/types';
import { usePrincipalLabels } from '../lib/usePrincipalLabels';
import { LIVE_STATES, progressSteps, whoDoesWhat, type LiveState } from '../lib/whoDoesWhat';
import { whenWords } from '../lib/workStatus';
import { useWorkspace } from '../workspace/WorkspaceContext';

/**
 * Who is doing what, as DevWeave was told: one row for each agent or person on a timeline, what needs somebody at the top, and the
 * latest steps in plain sentences. Studio asks again every few seconds while the page is being looked at.
 */

const POLL_MS = 5000;
/** The steps change less often than what is in hand, and are more to read. */
const STEPS_EVERY = 3;
const STEPS = 200;
const FEED = 30;
const SPANS = [{ hours: 3, name: '3 hours' }, { hours: 12, name: '12 hours' }, { hours: 48, name: '2 days' }];

interface Snapshot {
  plan: PlanStatus | null;
  runtimes: Runtime[];
  stopped: Set<string>;
  leases: Lease[];
  packages: WorkPackageStatus[];
  workItems: WorkItem[];
  history: HistoryEntry[];
  messages: CoordinationMessage[];
  at: number;
}

interface FeedEntry {
  id: string;
  at: string;
  who: string;
  what: string;
  subject: string | null;
  detail: string | null;
  link: { to: string; text: string } | null;
}

const asList = <T,>(value: unknown): T[] => (Array.isArray(value) ? (value as T[]) : []);

export function LiveOperationsPage() {
  const { tenantId, project, live } = useWorkspace();
  const projectId = project?.id;
  const nameOf = usePrincipalLabels();
  const [snapshot, setSnapshot] = useState<Snapshot | null>(null);
  const [problem, setProblem] = useState<string | null>(null);
  const [hours, setHours] = useState(SPANS[0].hours);
  const [chosen, setChosen] = useState<string | null>(null);
  const [fresh, setFresh] = useState<ReadonlySet<string>>(new Set());
  const slow = useRef<{ round: number; history: HistoryEntry[]; messages: CoordinationMessage[] }>({ round: 0, history: [], messages: [] });
  const seen = useRef<Set<string> | null>(null);

  useEffect(() => {
    setSnapshot(null);
    setProblem(null);
    setChosen(null);
    slow.current = { round: 0, history: [], messages: [] };
    seen.current = null;
  }, [tenantId, projectId, live]);

  const read = useCallback(async (): Promise<{ next: Snapshot; problem: string | null } | null> => {
    if (!live || !tenantId || !projectId) return null;
    const base = `/tenants/${tenantId}/projects/${projectId}`;
    let failed: string | null = null;
    const soft = async <T,>(path: string, fallback: T): Promise<T> => {
      try {
        return await apiFetch<T>(path);
      } catch (error) {
        failed = error instanceof ApiError && error.status === 401
          ? 'You are signed out. Sign in again to see what is going on.'
          : 'Some of this could not be read, so it may be incomplete. It is tried again by itself.';
        return fallback;
      }
    };

    const campaigns = asList<Campaign>(await soft(`${base}/coordination/campaigns`, []));
    const [plan, runtimes, stops, leases, workItems, ...packages] = await Promise.all([
      soft<PlanStatus | null>(`${base}/coordination/plan-status`, null),
      soft<unknown>(`${base}/coordination/runtimes`, []),
      soft<unknown>(`${base}/coordination/stops`, []),
      soft<unknown>(`${base}/coordination/leases`, []),
      soft<unknown>(`${base}/work-items`, []),
      ...campaigns.filter((campaign) => ['Active', 'Proposed'].includes(campaign.status)).map((campaign) => soft<unknown>(`${base}/coordination/campaigns/${campaign.id}/packages`, [])),
    ]);
    if (slow.current.round % STEPS_EVERY === 0) {
      const [history, channels] = await Promise.all([soft<unknown>(`${base}/history?limit=${STEPS}`, slow.current.history), soft<unknown>(`${base}/coordination/channels`, [])]);
      const busy = asChannelList(channels).filter((channel) => channel.sequenceHighWatermark > 0).slice(0, 12);
      const pages = await Promise.all(busy.map((channel) =>
        soft<unknown>(`${base}/coordination/channels/${channel.id}/messages?afterSequence=${Math.max(0, channel.sequenceHighWatermark - 20)}&limit=20`, [])));
      slow.current = { ...slow.current, history: asList(history), messages: pages.flatMap(asMessageList) };
    }
    slow.current.round += 1;

    return {
      problem: failed,
      next: {
        plan,
        runtimes: asList(runtimes),
        stopped: new Set(asList<AgentStop>(stops).map((stop) => stop.agentId)),
        leases: asList(leases),
        packages: packages.flatMap((batch) => asList<WorkPackageStatus>(batch)),
        workItems: asList(workItems),
        history: slow.current.history,
        messages: slow.current.messages,
        at: Date.now(),
      },
    };
  }, [live, tenantId, projectId]);

  useEffect(() => {
    let cancelled = false;
    let timer: number | undefined;
    const round = async () => {
      // Nobody looks at a hidden page.
      if (!document.hidden) {
        const answer = await read();
        if (cancelled) return;
        if (answer) {
          setSnapshot(answer.next);
          setProblem(answer.problem);
        }
      }
      timer = window.setTimeout(() => void round(), POLL_MS);
    };
    const back = () => {
      if (document.hidden) return;
      window.clearTimeout(timer);
      void round();
    };
    void round();
    document.addEventListener('visibilitychange', back);
    return () => {
      cancelled = true;
      window.clearTimeout(timer);
      document.removeEventListener('visibilitychange', back);
    };
  }, [read]);

  const actors = useMemo(() => (snapshot ? whoDoesWhat({ ...snapshot, nameOf }, snapshot.at) : []), [snapshot, nameOf]);
  const onlyProgress = useMemo(() => progressSteps(snapshot?.history ?? []), [snapshot?.history]);
  const feed = useMemo(() => (snapshot ? latestSteps(snapshot, onlyProgress, nameOf) : []), [snapshot, onlyProgress, nameOf]);

  useEffect(() => {
    if (!snapshot) return;
    const before = seen.current;
    seen.current = new Set(feed.map((entry) => entry.id));
    if (!before) return;
    const added = feed.filter((entry) => !before.has(entry.id)).map((entry) => entry.id);
    if (added.length > 0) setFresh(new Set(added));
  }, [feed, snapshot]);

  const now = snapshot?.at ?? Date.now();
  const counts = (Object.keys(LIVE_STATES) as LiveState[]).map((state) => ({ state, count: actors.filter((actor) => actor.state === state).length })).filter((entry) => entry.count > 0);
  const needs = actors.flatMap((actor) => actor.jobs.filter((job) => job.state === 'stuck').map((job) => ({ actor, job })));
  const selected = actors.find((actor) => actor.id === chosen) ?? actors[0] ?? null;
  const oldest = snapshot?.history.at(-1);
  const cutOff = snapshot !== null && snapshot.history.length >= STEPS && oldest !== undefined && new Date(oldest.at).getTime() > now - hours * 3_600_000;

  return (
    <div className="space-y-6">
      <section className="panel rounded-2xl px-6 py-6">
        <div className="flex flex-wrap items-start justify-between gap-4">
          <div>
            <p className="text-[11px] font-semibold uppercase tracking-[0.18em] text-[var(--signal)]">Live</p>
            <h2 className="font-display mt-2 text-3xl font-bold tracking-tight">Who is doing what</h2>
            <p className="mt-2 max-w-2xl text-sm leading-relaxed text-[var(--muted)]">
              What agents and people told DevWeave. An agent that says nothing is shown with its last step, not as busy.
            </p>
          </div>
          <div className="sm:text-right">
            <span className={`live-ops-pulse ${live && !problem ? 'is-live' : ''}`}>
              <span className="live-ops-pulse-dot" aria-hidden="true" />
              {!live ? 'Not connected' : snapshot ? `Updated ${new Date(snapshot.at).toLocaleTimeString()}` : 'Reading…'}
            </span>
            {snapshot?.plan?.currentPlanVersion ? (
              <p className="mt-2 text-xs text-[var(--muted)]">Plan v{versionName(snapshot.plan.currentVersion, snapshot.plan.currentPlanVersion)}</p>
            ) : null}
          </div>
        </div>
        {counts.length > 0 ? (
          <p className="mt-4 flex flex-wrap gap-x-5 gap-y-1 text-sm" aria-label="How many">
            {counts.map(({ state, count }) => <span key={state}><strong>{count}</strong> {LIVE_STATES[state].word.toLowerCase()}</span>)}
          </p>
        ) : null}
        {problem ? <p role="alert" className="mt-4 text-sm text-amber-900">{problem}</p> : null}
      </section>

      {needs.length > 0 ? (
        <ul aria-label="Needs you" className="space-y-2">
          {needs.map(({ actor, job }) => (
            <li key={`${actor.id} ${job.id}`} className="flex flex-wrap items-baseline gap-x-3 gap-y-1 rounded-xl bg-rose-50 px-5 py-3 text-sm text-rose-900">
              <span className="min-w-0 break-words"><strong>{actor.name}</strong> is stuck on “{job.title}”{job.why ? `: ${job.why}` : '.'}</span>
              <Link className="font-semibold underline" to={job.to}>Help it on</Link>
            </li>
          ))}
        </ul>
      ) : null}

      <div className="grid items-start gap-6 xl:grid-cols-[minmax(0,2.2fr)_minmax(0,1fr)]">
        <div className="min-w-0">
        <Panel
          title="Agents and people"
          subtitle="What they did, what they have in hand, and until when. Choose one to see more."
          actions={
            <label className="hidden text-xs font-semibold text-[var(--muted)] md:block">
              Look back{' '}
              <select className="field ml-1 inline-block w-auto py-1 text-xs" value={hours} onChange={(event) => setHours(Number(event.target.value))}>
                {SPANS.map((span) => <option key={span.hours} value={span.hours}>{span.name}</option>)}
              </select>
            </label>
          }
        >
          {!live ? <EmptyState label="Sign in to see who is working." />
            : !snapshot ? <EmptyState label="Reading…" />
            : actors.length === 0 ? <EmptyState label="Nobody has started anything yet. An agent shows up here as soon as it connects." />
            : <WhoTimeline actors={actors} chosen={selected?.id ?? null} onChoose={setChosen} hours={hours} now={now} />}
          {cutOff ? <p className="border-t border-[var(--line)] px-5 py-3 text-xs text-[var(--muted)]">A lot happened, so steps from before {whenWords(oldest.at, new Date(now))} are not shown. Activity has them.</p> : null}
        </Panel>
        </div>

        {/* Next to both on a wide screen. On a narrow one it comes right after the rows it belongs to. */}
        <div className="min-w-0 xl:row-span-2">
          {selected ? <div className="panel overflow-hidden rounded-2xl xl:sticky xl:top-6"><WhoDetail actor={selected} onlyProgress={onlyProgress} now={now} /></div> : null}
        </div>

        <div className="min-w-0">
          <Panel title="What just happened" subtitle="Newest first. A report is what an agent says, not a check." actions={<Link className="text-xs font-semibold text-[var(--signal)] hover:underline" to="/activity">See all →</Link>}>
            {feed.length === 0 ? <EmptyState label={live ? 'Nothing happened yet.' : 'Steps appear here once you are signed in.'} /> : (
              <ol className="max-h-[34rem] divide-y divide-[var(--line)] overflow-y-auto">
                {feed.map((entry) => (
                  <li key={entry.id} className={`live-ops-feed-item px-5 py-3 text-sm ${fresh.has(entry.id) ? 'is-fresh' : ''}`}>
                    <p className="break-words"><span className="font-semibold">{entry.who}</span> {entry.what}{entry.subject ? <span className="font-semibold"> {entry.subject}</span> : null}</p>
                    {entry.detail ? <p className="mt-0.5 break-words text-[var(--muted)]">{entry.detail}</p> : null}
                    <p className="mt-0.5 text-xs text-[var(--muted)]">
                      {whenWords(entry.at, new Date(now))}
                      {entry.link ? <> · <Link className="font-semibold text-[var(--signal)] hover:underline" to={entry.link.to}>{entry.link.text}</Link></> : null}
                    </p>
                  </li>
                ))}
              </ol>
            )}
          </Panel>
        </div>
      </div>
    </div>
  );
}

/** The steps of the history, with what agents wrote to each other. */
function latestSteps(snapshot: Snapshot, onlyProgress: ReadonlySet<string>, nameOf: (id?: string | null) => string): FeedEntry[] {
  // The same names as on the timeline. The history knows people by the name they have.
  const agentName = (id: string) => {
    const label = nameOf(id);
    return label.endsWith(' (agent)') ? label.replace(/ \(agent\)$/, '') : null;
  };
  const steps = snapshot.history.map((entry): FeedEntry => {
    const work = entry.action === 'change_set.recorded' ? snapshot.packages.find((candidate) => candidate.objective === entry.subject) : undefined;
    return {
      id: entry.id,
      at: entry.at,
      who: agentName(entry.actorId) ?? entry.actor,
      what: onlyProgress.has(entry.id) ? 'still works on' : historyWords(entry),
      subject: entry.subject ?? null,
      detail: historyDetail(entry),
      link: entry.action !== 'change_set.recorded' ? null : { to: work ? `/source-control#package-${work.id}` : '/source-control#work', text: 'See its commit' },
    };
  });
  const messages = snapshot.messages.map((message): FeedEntry => ({
    id: message.id,
    at: message.createdAt,
    who: nameOf(message.senderId).replace(/ \(agent\)$/, ''),
    what: 'wrote to the others:',
    subject: null,
    detail: summarizeCoordinationPayload(messagePayloadText(message)) || null,
    link: { to: '/coordination', text: 'Open the conversation' },
  }));
  return [...steps, ...messages].sort((left, right) => new Date(right.at).getTime() - new Date(left.at).getTime()).slice(0, FEED);
}
