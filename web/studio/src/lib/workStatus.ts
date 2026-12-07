import type { WorkItem } from './types';

/**
 * Says in plain words where a piece of work stands and what happens next. DevWeave keeps four separate facts about it (what is
 * planned, what was reported, whether it was checked and whether it was approved) and a claim; a person wants one sentence.
 */

/** What a person looks for, in the order they need it. */
export type WorkGroup = 'person' | 'progress' | 'ready' | 'waiting' | 'done' | 'cancelled';

export const WORK_GROUPS: { group: WorkGroup; title: string; hint: string }[] = [
  { group: 'person', title: 'Needs a person', hint: 'Nothing more happens here until somebody decides.' },
  { group: 'progress', title: 'Being built', hint: 'An agent or a person is working on it.' },
  { group: 'ready', title: 'Ready to start', hint: 'The next free agent takes the most important one.' },
  { group: 'waiting', title: 'Waiting', hint: 'Something else has to be finished first.' },
  { group: 'done', title: 'Done', hint: 'Built, checked and approved.' },
  { group: 'cancelled', title: 'Cancelled', hint: 'No longer part of the plan.' },
];

/** What a person can usefully do next. The rest stays under "More". */
export type WorkStep = 'check' | 'approve' | 'release' | 'sendBack' | 'offerAgain' | 'goOn' | null;

export interface WorkStatus {
  group: WorkGroup;
  tone: 'attention' | 'active' | 'calm' | 'good';
  /** A few words for the list: "Finished, needs checking". */
  short: string;
  /** One or two full sentences for the page: who did what, and what happens next. */
  explain: string;
  next: WorkStep;
  /** True when only the two-person rule is in the way, which an Owner can change. */
  needsSecondPerson?: boolean;
}

export interface WorkContext {
  items: WorkItem[];
  /** Who somebody is, such as "You" or "Builder (agent)". */
  nameOf: (id?: string | null) => string;
  /** The person looking at the page. */
  me?: string | null;
  /** Other people who may check and approve. Null when that is not known. */
  otherReviewers?: number | null;
  /** The project lets whoever checked the work approve it too. */
  soloApproval?: boolean;
  now?: Date;
}

const isAre = (name: string) => (name === 'You' ? 'You are' : `${name} is`);

/** "today at 14:30", "tomorrow at 09:00", "12 Dec at 09:00". */
export function whenWords(value: string | null | undefined, now = new Date()): string | null {
  if (!value) return null;
  const date = new Date(value);
  if (Number.isNaN(date.getTime())) return null;
  const day = (moment: Date) => new Date(moment.getFullYear(), moment.getMonth(), moment.getDate()).getTime();
  const days = Math.round((day(date) - day(now)) / 86_400_000);
  const time = date.toLocaleTimeString(undefined, { hour: '2-digit', minute: '2-digit' });
  const on = days === 0 ? 'today' : days === 1 ? 'tomorrow' : days === -1 ? 'yesterday' : date.toLocaleDateString(undefined, { day: 'numeric', month: 'short' });
  return `${on} at ${time}`;
}

/** "20 minutes", "3 hours", "2 days". */
export function durationWords(minutes: number): string {
  const say = (count: number, unit: string) => `${count} ${unit}${count === 1 ? '' : 's'}`;
  if (minutes < 60) return say(Math.max(1, Math.round(minutes)), 'minute');
  if (minutes < 48 * 60) return say(Math.round(minutes / 60), 'hour');
  return say(Math.round(minutes / (24 * 60)), 'day');
}

/** The work this one waits for: what it depends on that nobody has reported finished. */
export function waitingFor(item: WorkItem, items: WorkItem[]): WorkItem[] {
  return (item.dependsOn ?? [])
    .filter((id) => !item.goesOnWithout?.includes(id))
    .map((id) => items.find((other) => other.id === id))
    .filter((other): other is WorkItem => Boolean(other) && other!.reportedState !== 'Completed');
}

/** Work that was cancelled is never finished, so whatever waits for it waits for a person's decision. */
const willNeverFinish = (item: WorkItem) => item.plannedState === 'Cancelled' && item.reportedState !== 'Completed';

/**
 * What a piece of work builds on that is no longer finished. Work starts as soon as what it needs is reported finished, before a
 * person has looked at that, and a person may send it back afterwards.
 */
export function unfinishedBelow(item: WorkItem, items: WorkItem[]): WorkItem[] {
  if (item.reportedState === 'NotStarted' || item.plannedState === 'Cancelled') return [];
  return waitingFor(item, items).filter((other) => !willNeverFinish(other));
}

export function describeWork(item: WorkItem, context: WorkContext): WorkStatus {
  const { items, nameOf, now = new Date() } = context;
  if (item.plannedState === 'Cancelled') {
    return { group: 'cancelled', tone: 'calm', short: 'Cancelled', explain: 'This is no longer part of the plan. No agent picks it up.', next: null };
  }

  switch (item.reportedState) {
    case 'Completed':
      return describeFinished(item, context);
    case 'Failed':
      return {
        group: 'person', tone: 'attention', short: 'Could not be finished', next: 'sendBack',
        explain: `${nameOf(item.reportedBy)} could not finish this. The history says why. Put it back when another try makes sense.`,
      };
    case 'Blocked':
      return {
        group: 'person', tone: 'attention', short: 'Stuck, says who is building it', next: 'sendBack',
        explain: `${nameOf(item.reportedBy)} cannot go on. The history says what is missing. Put it back once that is solved.`,
      };
    case 'InProgress':
      return describeBuilding(item, nameOf, now);
    default:
      break;
  }

  if (item.claim?.state === 'NeedsAttention') {
    return {
      group: 'person', tone: 'attention', short: 'Agents keep giving it back', next: 'offerAgain',
      explain: `Agents took it and gave it back ${item.claim.giveBackCount ?? 3} times. The history says why. Put right what is in the way, then let them try again.`,
    };
  }

  const waits = waitingFor(item, items);
  const gone = waits.filter(willNeverFinish);
  if (gone.length > 0) {
    const names = gone.map((other) => `“${other.title}”`).join(' and ');
    return {
      group: 'person', tone: 'attention', short: `Waits for ${gone[0].title}, which was cancelled`, next: 'goOn',
      explain: `It was to start after ${names}, which ${gone.length === 1 ? 'was' : 'were'} cancelled. Decide whether it can be done without ${gone.length === 1 ? 'that' : 'them'}.`,
    };
  }
  if (waits.length > 0) {
    const more = waits.length > 1 ? ` and ${waits.length - 1} more` : '';
    return {
      group: 'waiting', tone: 'calm', short: `Waits for ${waits[0].title}${more}`, next: null,
      explain: `It can start when ${waits.length === 1 ? `“${waits[0].title}” is` : `${waits.length} other pieces of work are`} finished.`,
    };
  }
  if (item.plannedState === 'Planned' || item.plannedState === 'Ready') {
    return { group: 'ready', tone: 'calm', short: 'Ready for an agent', explain: 'Nothing is in the way. The next agent that asks for work can take it.', next: null };
  }
  return {
    group: 'waiting', tone: 'calm', next: null,
    short: item.plannedState === 'Blocked' ? 'On hold in the plan' : 'Not offered to agents',
    explain: item.plannedState === 'Blocked'
      ? 'The plan has this on hold, so no agent picks it up.'
      : 'The plan says somebody is on it, so no agent picks it up, but nobody has reported a start.',
  };
}

function describeFinished(item: WorkItem, { nameOf, me, otherReviewers: others, soloApproval }: WorkContext): WorkStatus {
  const builder = nameOf(item.reportedBy);
  if (item.approvalState === 'Approved') {
    const checker = nameOf(item.verifiedBy);
    const decided = !item.approvedBy || !item.verifiedBy
      ? 'It was checked and approved.'
      : item.approvedBy === item.verifiedBy
        ? `${checker} checked and approved it.`
        : `${checker} checked it and ${nameOf(item.approvedBy) === 'You' ? 'you' : nameOf(item.approvedBy)} approved it.`;
    return { group: 'done', tone: 'good', short: 'Done', explain: `${builder} built it. ${decided}`, next: null };
  }
  if (item.approvalState === 'Rejected') {
    return {
      group: 'person', tone: 'attention', short: 'Not accepted, needs rework', next: 'sendBack',
      explain: `${item.approvedBy ? nameOf(item.approvedBy) : 'A reviewer'} did not accept it. The history says why. Send it back so an agent can do it again.`,
    };
  }
  const nobodyElse = others === 0 ? ' Nobody else in this workspace can do that yet.' : '';
  if (item.verificationState === 'Verified') {
    const checker = nameOf(item.verifiedBy);
    if (me && me === item.verifiedBy && me !== item.reportedBy && soloApproval) {
      return { group: 'person', tone: 'attention', short: 'Checked, needs approval', explain: 'You checked it. Approve it if you are sure.', next: 'approve' };
    }
    // The person who built or checked it may not approve it as well.
    if (me && (me === item.verifiedBy || me === item.reportedBy)) {
      return {
        group: 'person', tone: 'attention', short: 'Checked, waits for someone else’s approval', next: null, needsSecondPerson: me === item.verifiedBy && me !== item.reportedBy,
        explain: `${me === item.verifiedBy ? 'You checked it' : 'You built it'}, so someone else has to approve it.${nobodyElse}`,
      };
    }
    return { group: 'person', tone: 'attention', short: 'Checked, needs approval', explain: `${builder} built it and ${checker} checked it. Approve it if you agree.`, next: 'approve' };
  }
  if (me && me === item.reportedBy) {
    return {
      group: 'person', tone: 'attention', short: 'Finished, waits for someone else’s check', next: null,
      explain: `You reported it finished, so someone else has to check it.${nobodyElse}`,
    };
  }
  return { group: 'person', tone: 'attention', short: 'Finished, needs checking', explain: `${builder} says it is finished. Check that it does what it should.`, next: 'check' };
}

function describeBuilding(item: WorkItem, nameOf: WorkContext['nameOf'], now: Date): WorkStatus {
  const claim = item.claim;
  const holder = nameOf(claim?.holderId ?? item.reportedBy);
  const by = whenWords(claim?.expectedFinishBy, now);
  const late = durationWords(claim?.overdueMinutes ?? claim?.idleMinutes ?? 0);
  switch (claim?.state) {
    case 'NeedsAttention':
      return {
        group: 'person', tone: 'attention', short: 'Nobody is moving it', next: 'release',
        explain: `${holder} took it and stopped reporting${by ? `; it was promised for ${by}` : ''}. Agents no longer take it over by themselves. Release it so another agent can start, or find out what happened.`,
      };
    case 'Stale':
      return {
        group: 'progress', tone: 'attention', short: `${holder}, ${late} late`, next: 'release',
        explain: `${isAre(holder)} ${late} past the promised time. The next agent that asks for work takes it over.`,
      };
    case 'Overdue':
      return {
        group: 'progress', tone: 'active', short: `${holder}, ${late} late`, next: null,
        explain: `${isAre(holder)} ${late} past the promised time. If it gets much later, another agent takes it over.`,
      };
    default:
      return {
        group: 'progress', tone: 'active', short: by ? `${holder}, until ${by}` : `${holder} is on it`, next: null,
        explain: `${isAre(holder)} building it${by ? ` and promised to finish ${by}` : ''}.`,
      };
  }
}

/** Built, checked, approved: how far it is, and who took each step. */
export function workSteps(item: WorkItem, nameOf: WorkContext['nameOf']): { label: string; done: boolean; by: string | null }[] {
  const built = item.reportedState === 'Completed';
  const checked = item.verificationState === 'Verified';
  const approved = item.approvalState === 'Approved';
  return [
    { label: 'Built', done: built, by: built && item.reportedBy ? nameOf(item.reportedBy) : null },
    { label: 'Checked', done: checked, by: checked && item.verifiedBy ? nameOf(item.verifiedBy) : null },
    { label: 'Approved', done: approved, by: approved && item.approvedBy ? nameOf(item.approvedBy) : null },
  ];
}

export interface WorkTransition {
  id: string;
  dimension: string;
  fromState: string;
  toState: string;
  actorId: string;
  reason: string;
  recordedAt: string;
  version: number;
}

export interface WorkEvent {
  id: string;
  who: string;
  what: string;
  reason: string | null;
  at: string;
}

/**
 * The history as things people and agents did, newest first. One action can change several facts at once, and a person who
 * sends work back did one thing, not four, so the changes that only follow from another are left out.
 */
export function workHistory(transitions: WorkTransition[], nameOf: WorkContext['nameOf']): WorkEvent[] {
  const ordered = [...transitions].sort((a, b) => a.version - b.version);
  const events: WorkEvent[] = [];
  let holder: string | null = null;
  for (let i = 0; i < ordered.length; i += 1) {
    const change = ordered[i];
    const add = (what: string) =>
      events.push({ id: change.id, who: nameOf(change.actorId), what, reason: forPeople(change.reason), at: change.recordedAt });
    if (change.dimension === 'Reported') {
      // Put back by a reviewer: reopened and released in one go.
      const release = ordered.slice(i + 1).find((later) => later.dimension === 'Reported');
      const sentBack = change.fromState !== 'NotStarted' && change.toState === 'InProgress' && release?.toState === 'NotStarted' &&
        release.actorId === change.actorId && release.reason === change.reason;
      if (sentBack) {
        add('sent it back');
        i = ordered.indexOf(release!);
        holder = null;
        continue;
      }
    }
    if (change.dimension === 'Reported' && change.toState === 'InProgress') {
      const takenOver = change.fromState === 'InProgress' && holder !== null && holder !== change.actorId;
      holder = change.actorId;
      if (takenOver) {
        add('took it over');
        continue;
      }
    }
    if (change.dimension === 'Reported' && change.toState === 'NotStarted' && change.fromState !== 'NotStarted') {
      const other = holder !== null && holder !== change.actorId;
      holder = null;
      // Cancelling work ends the claim on it. That is one thing somebody did, and it is told already.
      const before = ordered[i - 1];
      if (before?.dimension === 'Planned' && before.toState === 'Cancelled' && before.actorId === change.actorId && before.reason === change.reason) continue;
      add(other ? 'took it away' : 'gave it back');
      continue;
    }
    // A check or an approval that stopped counting because the work was reopened.
    if ((change.dimension === 'Verification' && change.toState === 'Unverified') || (change.dimension === 'Approval' && change.toState === 'Pending')) continue;
    add(wordsFor(change));
  }
  return events.reverse();
}

/** What was written with a change, without the parts the system adds for agents: tool names and ids. */
function forPeople(reason: string): string | null {
  const said = reason
    .replace('Claimed through claim_next_ready_work_item.', '')
    .replace(/ ?[(]previous holder [0-9a-f-]{36}[)]/, '')
    .replace(/Estimated (\d+)-(\d+) minutes[.]/, (_, min: string, max: string) => `Expects to need ${durationWords(Number(min))} to ${durationWords(Number(max))}.`)
    .trim();
  return said || null;
}

function wordsFor({ dimension, fromState, toState }: WorkTransition): string {
  switch (`${dimension}:${toState}`) {
    case 'Reported:InProgress':
      return fromState === 'InProgress' ? 'reported progress' : fromState === 'NotStarted' ? 'started on it' : 'went on with it';
    case 'Reported:Completed':
      return 'finished it';
    case 'Reported:Failed':
      return 'could not finish it';
    case 'Reported:Blocked':
      return 'got stuck';
    case 'Reported:NotStarted':
      return 'offered it to agents again';
    case 'Verification:Verified':
      return 'checked it';
    case 'Approval:Approved':
      return 'approved it';
    case 'Approval:Rejected':
      return 'did not accept it';
    case 'Planned:Planned':
      return fromState === 'Cancelled' ? 'brought it back into the plan' : 'planned it';
    case 'Planned:Ready':
      return 'marked it ready';
    case 'Planned:InProgress':
      return 'marked it as started in the plan';
    case 'Planned:Blocked':
      return 'put it on hold';
    case 'Planned:Cancelled':
      return 'cancelled it';
    case 'Details:goes on':
      return 'decided that it goes on';
    case 'Details:replanned':
      return 'changed its description';
    default:
      return `changed ${dimension.toLowerCase()} to ${toState.toLowerCase()}`;
  }
}
