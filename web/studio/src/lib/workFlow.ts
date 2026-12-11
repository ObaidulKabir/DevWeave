import { isDecided, type WorkRow } from './sourceControl';
import type { IntegrationQueueItem, MergeReadiness, SourceControlFinding, WorkItem } from './types';
import { whenWords } from './workStatus';

/**
 * How far a piece of work is on its way to the main branch, and what happens next. Four separate facts, as rule 8 of
 * docs/control-plane-rules.md asks: none of them is worked out from another one.
 */
export type FlowStep = 'pushed' | 'reported' | 'accepted' | 'merged';
export const FLOW_STEPS: [FlowStep, string][] = [['pushed', 'Pushed'], ['reported', 'Agent says it works'], ['accepted', 'Accepted'], ['merged', 'Merged']];

export interface WorkFlow {
  row: WorkRow;
  /** What somebody asked to integrate, the newest first. */
  asks: IntegrationQueueItem[];
  merges: MergeReadiness[];
  findings: SourceControlFinding[];
  steps: Record<FlowStep, 'done' | 'problem' | 'open'>;
  /** you: a person has to do something. going: it goes on by itself. merged: GitHub said so. */
  group: 'you' | 'going' | 'merged';
  /** One sentence: what happens next. */
  says: string;
  at: number;
}

export function workFlow(row: WorkRow, queue: IntegrationQueueItem[], merges: MergeReadiness[], findings: SourceControlFinding[], workItems: WorkItem[] = []): WorkFlow {
  const own = <T,>(entries: T[], packageOf: (entry: T) => string | null | undefined) => (row.packageId ? entries.filter((entry) => packageOf(entry) === row.packageId) : []);
  const asks = own(queue, (item) => item.changeSet?.workPackageId).sort((left, right) => right.createdAt.localeCompare(left.createdAt));
  const pulls = own(merges, (entry) => entry.workPackageId);
  const noted = own(findings, (entry) => entry.workPackageId).sort((left, right) => right.seenAt.localeCompare(left.seenAt));

  const waiting = asks.filter((item) => !isDecided(item.status));
  const latest = asks[0];
  // A pull request knows whether its newest commit was accepted. Without one, the newest request says it.
  const asked = pulls.map((pull) => pull.asks.find((ask) => ask.ask === 'Accepted')?.met);
  const accepted = asked.length > 0 ? asked.every(Boolean) : latest?.status === 'Accepted';
  const mergedPull = row.pullRequests.find((pull) => pull.state === 'Merged');
  const mergedAsk = asks.find((item) => item.onGitHub?.state === 'Merged');
  // Work that goes on after a merge has an open pull request again.
  const merged = (mergedPull !== undefined || mergedAsk !== undefined) && pulls.length === 0 && !row.pullRequests.some((pull) => pull.state === 'Open' || pull.state === 'Draft');
  const early = merged && latest !== undefined && latest.status !== 'Accepted';
  const broken = noted.filter((entry) => entry.outcome !== 'Unknown');
  const rules = pulls.some((pull) => pull.asks.some((ask) => ask.ask === 'KeepsToRules' && !ask.met));
  const breaks = !merged && (pulls.length > 0 ? rules : broken.length > 0);
  // An agent reports on what it took: the work package, or the work items it stands for. The newest report counts.
  const items = workItems.filter((item) => row.itemIds.includes(item.id));
  const said = items.filter((item) => ['Completed', 'Blocked', 'Failed'].includes(item.reportedState));
  const onItems = said.length > 0 && (!row.report || Math.max(...said.map((item) => Date.parse(item.updatedAt ?? '') || 0)) > (Date.parse(row.report.recordedAt) || 0));
  const halted = onItems ? said.find((item) => item.reportedState !== 'Completed') : undefined;
  const works = onItems ? !halted && (said.length === items.length || row.report?.kind === 'Succeeded') : row.report?.kind === 'Succeeded';
  const stuck = !merged && (halted !== undefined || (!onItems && row.report?.kind === 'Blocked'));
  const ready = pulls.find((pull) => pull.ready && !pull.draft);
  const off = pulls.flatMap((pull) => pull.asks).find((ask) => ask.ask === 'OnPlan' && !ask.met);

  const [group, says]: [WorkFlow['group'], string] = early ? ['you', latest.status === 'Rejected' ? 'It was merged on GitHub, although it was rejected here.' : 'It was merged on GitHub before anybody accepted it here.']
    : merged ? ['merged', `Merged on GitHub, ${whenWords(mergedPull?.updatedAt ?? mergedAsk?.onGitHub?.changedAt)}.`]
    : off ? ['you', off.says]
    : waiting.length > 0 ? ['you', 'An agent asks you to look at it and accept it.']
    : ready ? ['you', `Everything is there. Merge pull request #${ready.number} on GitHub.`]
    : breaks ? ['you', 'A push did not keep to your rules.']
    : stuck ? ['you', halted ? `Its agent is stuck on ${halted.key} ${halted.title}.` : `Its agent is stuck: ${row.report?.blockedReason ?? row.report?.outcome}`]
    : latest?.status === 'Rejected' && !accepted ? ['going', 'You rejected it. Its agent changes it and asks again.']
    : accepted ? ['going', 'It is accepted. It can be merged once its pull request has everything.']
    : works ? ['going', 'Its agent has not asked to integrate it yet.']
    : ['going', 'Its agent is still working on it.'];

  return {
    row, asks, merges: pulls, findings: noted, group, says,
    steps: {
      pushed: breaks ? 'problem' : row.changeSets.length > 0 || row.pullRequests.length > 0 || pulls.length > 0 ? 'done' : 'open',
      reported: halted || (!onItems && row.report?.kind === 'Blocked') ? 'problem' : works ? 'done' : 'open',
      accepted: accepted ? 'done' : latest?.status === 'Rejected' || early ? 'problem' : 'open',
      merged: merged ? 'done' : 'open',
    },
    at: Math.max(row.at, ...asks.map((item) => Date.parse(item.createdAt) || 0), ...noted.map((entry) => Date.parse(entry.seenAt) || 0)),
  };
}

/** What belongs to no piece of work on the page. It is listed on its own, so that nothing is lost. */
export function withoutWork(rows: WorkRow[], queue: IntegrationQueueItem[], findings: SourceControlFinding[]) {
  const known = new Set(rows.flatMap((row) => row.packageId ?? []));
  return {
    queue: queue.filter((item) => !known.has(item.changeSet?.workPackageId ?? '')),
    findings: findings.filter((entry) => !known.has(entry.workPackageId ?? '')),
  };
}

/** The tabs of the Source control page, with the older addresses that lead to each. */
export const SOURCE_CONTROL_TABS = [
  { id: 'work', label: 'Work', parts: ['work', 'integration', 'noticed'] },
  { id: 'repositories', label: 'Repositories', parts: ['repositories', 'github', 'pins', 'setup'] },
  { id: 'controls', label: 'Rules for agents', parts: ['controls'] },
] as const;
export type SourceControlTab = (typeof SOURCE_CONTROL_TABS)[number]['id'];

/** Null when the address names no part of the page. */
export function tabOf(hash: string): SourceControlTab | null {
  const part = hash.replace(/^#/, '');
  if (/^(item|package)-/.test(part)) return 'work';
  return SOURCE_CONTROL_TABS.find((tab) => (tab.parts as readonly string[]).includes(part))?.id ?? null;
}
