import { useEffect, useMemo, useRef, useState } from 'react';
import { useLocation, useNavigate, useSearchParams } from 'react-router-dom';
import { useAuth } from '../auth/AuthContext';
import { AgentPushCallout } from '../components/AgentPushCallout';
import { WorkDetail } from '../components/work/WorkDetail';
import { WorkPlanForms } from '../components/work/WorkPlanForms';
import { WorkRelationBoard } from '../components/work/WorkRelationBoard';
import { WorkProposalsPanel } from '../components/WorkProposalsPanel';
import { channelMessageCount } from '../lib/coordination';
import { describeGitHub } from '../lib/pullRequests';
import type { WorkItem } from '../lib/types';
import { useFreshWork } from '../lib/useFreshWork';
import { usePrincipalLabels } from '../lib/usePrincipalLabels';
import { describeWork, WORK_GROUPS, type WorkGroup, type WorkStatus } from '../lib/workStatus';
import { useWorkspace } from '../workspace/WorkspaceContext';

const DOT: Record<WorkStatus['tone'], string> = {
  attention: 'bg-amber-500',
  active: 'bg-sky-500',
  calm: 'bg-slate-300',
  good: 'bg-emerald-500',
};

/** Groups people seldom open; the rest of the list would disappear under them. */
const FOLDED: WorkGroup[] = ['done', 'cancelled'];

const PRIORITY = ['Critical', 'High', 'Normal', 'Low'];

/** What the reader can act on first, then what matters most, then by key. */
function inOrder(a: Entry, b: Entry): number {
  const rank = ({ item }: Entry) => PRIORITY.indexOf(item.priority ?? 'Normal');
  return Number(a.status.next === null) - Number(b.status.next === null) || rank(a) - rank(b) || a.item.key.localeCompare(b.item.key, undefined, { numeric: true });
}

interface Entry {
  item: WorkItem;
  status: WorkStatus;
}

/**
 * What is being built, and what needs a person. The list says in words where each piece of work stands; the page beside it
 * explains one of them and offers the decision it waits for.
 */
export function WorkPage() {
  const { live, project, milestones, workItems, members, channels } = useWorkspace();
  const soloApproval = project?.soloApproval === true;
  const { principalId } = useAuth();
  const nameOf = usePrincipalLabels();
  const gitHub = useFreshWork();
  const gitHubConnected = gitHub.connected;
  const [params] = useSearchParams();
  const { hash } = useLocation();
  const navigate = useNavigate();
  const [milestoneId, setMilestoneId] = useState('');
  const detail = useRef<HTMLDivElement>(null);
  const postedMessages = useMemo(() => channelMessageCount(channels), [channels]);

  const otherReviewers = members.length === 0
    ? null
    : members.filter((member) => member.status === 'Active' && ['Owner', 'Admin'].includes(member.role) && member.principalId !== principalId).length;
  const entries: Entry[] = useMemo(
    () => workItems.map((item) => ({ item, status: describeWork(item, { items: workItems, nameOf, me: principalId, otherReviewers, soloApproval }) })),
    [workItems, nameOf, principalId, otherReviewers, soloApproval],
  );
  const shown = milestoneId ? entries.filter(({ item }) => (milestoneId === 'none' ? !item.milestoneId : item.milestoneId === milestoneId)) : entries;
  const groups = WORK_GROUPS.map((group) => ({ ...group, entries: shown.filter(({ status }) => status.group === group.group).sort(inOrder) })).filter((group) => group.entries.length > 0);

  const asked = params.get('item');
  const selected = entries.find(({ item }) => item.id === asked) ?? groups[0]?.entries[0] ?? null;

  /** Shows one piece of work. Somebody who came for the work plan stays there. */
  const show = (id: string | null) => navigate({ search: id ? `?item=${id}` : '', hash }, { replace: true });

  function open(id: string) {
    show(id);
    // On a narrow screen the explanation is below the list.
    if (hash !== '#board' && window.matchMedia?.('(max-width: 1023px)').matches) detail.current?.scrollIntoView({ behavior: 'smooth', block: 'start' });
  }

  // A filter that hides the work being read shows something the list no longer has.
  useEffect(() => {
    if (milestoneId && selected && !shown.includes(selected)) show(null);
  }, [milestoneId]); // eslint-disable-line react-hooks/exhaustive-deps

  // The page grows once the project loads, so it goes to the picture again when the work arrives.
  useEffect(() => {
    if (hash === '#board') document.getElementById('board')?.scrollIntoView?.({ block: 'start' });
  }, [hash, project?.id, workItems.length > 0]);

  return (
    <div className="space-y-5">
      <header>
        <p className="text-[11px] font-semibold uppercase tracking-[0.18em] text-[var(--signal)]">Plan · Work</p>
        <h2 className="font-display mt-1 text-2xl font-bold">What is being built, and what needs a person</h2>
        <Progress entries={shown} />
      </header>

      <details className="panel rounded-2xl px-5 py-3">
        <summary className="cursor-pointer text-sm font-semibold">How this works</summary>
        <ol className="mt-2 max-w-3xl list-decimal space-y-1 pl-5 text-sm leading-relaxed text-[var(--muted)]">
          <li>Agents take work that is ready by themselves, the most important first, and say how long they need.</li>
          <li>When an agent says it is finished, a person checks it against what the design asks for{gitHubConnected ? ', and against what GitHub says about its tests' : ''}.</li>
          {soloApproval ? (
            <li>In this project the same person may then approve it. Whoever built it can do neither.</li>
          ) : (
            <li>Another person then approves it. Whoever built or checked it cannot approve it as well.</li>
          )}
          <li>Work that waits for other work becomes ready as soon as that is finished.</li>
        </ol>
      </details>

      <AgentPushCallout pendingPlanImports={0} channelMessageCount={workItems.length === 0 ? postedMessages : 0} />
      <WorkProposalsPanel />

      {milestones.length > 0 ? (
        <div className="flex flex-wrap gap-2" role="group" aria-label="Show work by milestone">
          <Filter on={milestoneId === ''} onClick={() => setMilestoneId('')}>All work</Filter>
          {milestones.map((milestone) => (
            <Filter key={milestone.id} on={milestoneId === milestone.id} onClick={() => setMilestoneId(milestone.id)}>
              {milestone.title} <span className="font-normal opacity-75">{doneOf(entries.filter(({ item }) => item.milestoneId === milestone.id))}</span>
            </Filter>
          ))}
          {entries.some(({ item }) => !item.milestoneId) ? <Filter on={milestoneId === 'none'} onClick={() => setMilestoneId('none')}>No milestone</Filter> : null}
        </div>
      ) : null}

      <WorkRelationBoard onOpen={open} statusOf={(id) => entries.find(({ item }) => item.id === id)?.status} />

      <div className="grid items-start gap-5 lg:grid-cols-[minmax(0,22rem)_minmax(0,1fr)]">
        <div className="space-y-4">
          {groups.length === 0 ? (
            <p className="panel rounded-2xl px-5 py-8 text-sm text-[var(--muted)]">
              {live ? 'No work yet. It arrives with the plan an agent proposes, or when you accept work an agent suggests.' : 'Sign in to see the work.'}
            </p>
          ) : (
            <nav className="panel overflow-hidden rounded-2xl" aria-label="Work">
              {groups.map((group) =>
                FOLDED.includes(group.group) ? (
                  <details key={group.group} className="border-b border-[var(--line)] last:border-b-0" open={group.entries.some((entry) => entry === selected) || undefined}>
                    <summary className="cursor-pointer px-4 py-3 text-sm font-semibold">{group.title} <Count value={group.entries.length} /></summary>
                    <Rows entries={group.entries} selected={selected} onOpen={open} />
                  </details>
                ) : (
                  <section key={group.group} className="border-b border-[var(--line)] last:border-b-0" aria-labelledby={`group-${group.group}`}>
                    <div className="px-4 pb-1 pt-3">
                      <h3 id={`group-${group.group}`} className="text-sm font-semibold">{group.title} <Count value={group.entries.length} /></h3>
                      <p className="text-xs text-[var(--muted)]">{group.hint}</p>
                    </div>
                    <Rows entries={group.entries} selected={selected} onOpen={open} />
                  </section>
                ),
              )}
            </nav>
          )}
          <WorkPlanForms onCreated={open} />
        </div>
        <div ref={detail} className="scroll-mt-4">
          {selected ? <WorkDetail key={selected.item.id} item={selected.item} status={selected.status} nameOf={nameOf} onOpen={open} gitHubConnected={gitHubConnected} gitHubReadsTitles={gitHub.readsTitles} /> : null}
        </div>
      </div>
    </div>
  );
}

function doneOf(entries: Entry[]): string {
  const counted = entries.filter(({ status }) => status.group !== 'cancelled');
  return `${counted.filter(({ status }) => status.group === 'done').length} of ${counted.length}`;
}

function Progress({ entries }: { entries: Entry[] }) {
  const counted = entries.filter(({ status }) => status.group !== 'cancelled');
  if (counted.length === 0) return null;
  const count = (group: WorkGroup) => counted.filter(({ status }) => status.group === group).length;
  const done = count('done');
  const waiting = count('person');
  return (
    <div className="mt-3 max-w-2xl">
      <div className="h-2 overflow-hidden rounded-full bg-slate-200" role="progressbar" aria-label="Work that is done" aria-valuemin={0} aria-valuemax={counted.length} aria-valuenow={done}>
        <div className="h-full rounded-full bg-emerald-600" style={{ width: `${(done / counted.length) * 100}%` }} />
      </div>
      <p className="mt-1.5 text-sm text-[var(--muted)]">
        <strong className="text-[var(--ink)]">{done} of {counted.length} done.</strong>{' '}
        {waiting > 0 ? <strong className="text-amber-800">{waiting} {waiting === 1 ? 'needs' : 'need'} a person.</strong> : 'Nothing needs a person right now.'}{' '}
        {count('progress')} being built, {count('ready')} ready, {count('waiting')} waiting.
      </p>
    </div>
  );
}

function Count({ value }: { value: number }) {
  return <span className="font-normal text-[var(--muted)]">({value})</span>;
}

function Filter({ on, onClick, children }: { on: boolean; onClick: () => void; children: React.ReactNode }) {
  return (
    <button
      type="button"
      aria-pressed={on}
      className={`rounded-full border px-3 py-1.5 ${on ? 'border-[var(--signal)] bg-[var(--signal)] text-white' : 'border-[var(--line)] bg-white'}`}
      onClick={onClick}
    >
      <span className="text-xs font-semibold">{children}</span>
    </button>
  );
}

function Rows({ entries, selected, onOpen }: { entries: Entry[]; selected: Entry | null; onOpen: (id: string) => void }) {
  return (
    <ul className="pb-2">
      {entries.map((entry) => {
        const on = entry.item.id === selected?.item.id;
        const gitHub = entry.status.group === 'cancelled' ? null : describeGitHub(entry.item.pullRequests ?? []);
        return (
          <li key={entry.item.id}>
            <button
              type="button"
              aria-current={on ? 'true' : undefined}
              className={`flex w-full items-start gap-3 border-l-4 px-3 py-2 text-left ${on ? 'border-[var(--signal)] bg-teal-50/70' : 'border-transparent hover:bg-slate-50'}`}
              onClick={() => onOpen(entry.item.id)}
            >
              <span aria-hidden="true" className={`mt-1.5 h-2 w-2 shrink-0 rounded-full ${DOT[entry.status.tone]}`} />
              <span className="min-w-0">
                <span className="block text-sm font-semibold">{entry.item.title}</span>
                <span className="block text-xs text-[var(--muted)]">
                  {entry.status.short}
                  {gitHub?.short ? <span className={gitHub.tone === 'attention' ? 'font-semibold text-amber-800' : undefined}> · {gitHub.short}</span> : null}
                </span>
              </span>
            </button>
          </li>
        );
      })}
    </ul>
  );
}
