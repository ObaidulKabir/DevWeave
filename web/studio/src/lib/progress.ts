import type { HistoryEntry, Milestone, WorkItem } from './types';
import { describeWork } from './workStatus';

/** How far the planned work is. It compares with the plan and its dates, because that is what DevWeave has. */
export interface PlanProgress {
  total: number;
  /** Built, checked and approved. */
  done: number;
  /** Finished, stuck or left alone: a person has to do something. */
  person: number;
  building: number;
  toCome: number;
  /** Open milestones with a date, the next one first. */
  milestones: { id: string; title: string; dueAt: string; done: number; total: number; late: boolean }[];
  /** Work whose agent is past the time it promised. */
  overdue: number;
}

export function planProgress(items: WorkItem[], milestones: Milestone[], now = new Date()): PlanProgress {
  const groupOf = new Map(items.map((item) => [item.id, describeWork(item, { items, nameOf: () => '', now }).group]));
  const planned = items.filter((item) => groupOf.get(item.id) !== 'cancelled');
  const isDone = (item: WorkItem) => groupOf.get(item.id) === 'done';
  const inGroup = (...groups: string[]) => planned.filter((item) => groups.includes(groupOf.get(item.id)!)).length;
  return {
    total: planned.length,
    done: inGroup('done'),
    person: inGroup('person'),
    building: inGroup('progress'),
    toCome: inGroup('ready', 'waiting'),
    milestones: milestones
      .filter((milestone) => milestone.dueAt && !['Completed', 'Cancelled'].includes(milestone.state))
      .map((milestone) => {
        const own = planned.filter((item) => item.milestoneId === milestone.id);
        const done = own.filter(isDone).length;
        return { id: milestone.id, title: milestone.title, dueAt: milestone.dueAt!, done, total: own.length, late: new Date(milestone.dueAt!).getTime() < now.getTime() && (own.length === 0 || done < own.length) };
      })
      .sort((left, right) => left.dueAt.localeCompare(right.dueAt)),
    overdue: planned.filter((item) => item.claim?.state === 'Overdue' || item.claim?.state === 'Stale').length,
  };
}

/** What a list of steps comes to, in the order people care about it. */
const COUNTED: [string, (n: number) => string][] = [
  ['work.reported.completed', (n) => `${n} ${n === 1 ? 'piece of work' : 'pieces of work'} finished`],
  ['work.reported.blocked', (n) => `${n} got stuck`],
  ['work.approval.approved', (n) => `${n} approved`],
  ['change_set.recorded', (n) => `${n} ${n === 1 ? 'commit' : 'commits'}`],
  ['integration.decided', (n) => `${n} ${n === 1 ? 'integration' : 'integrations'} decided`],
  ['plan.baseline.locked', (n) => (n === 1 ? 'the plan was locked' : `the plan was locked ${n} times`)],
  ['knowledge.revision.approved', (n) => `${n} design ${n === 1 ? 'item' : 'items'} approved`],
  ['work.reported.inprogress', (n) => `${n} started`],
];

export function summarize(steps: HistoryEntry[], onlyProgress: ReadonlySet<string>): string[] {
  return COUNTED.flatMap(([action, words]) => {
    const count = steps.filter((step) => step.action === action && !onlyProgress.has(step.id)).length;
    return count > 0 ? [words(count)] : [];
  });
}

const VISIT_KEY = 'devweave.studio.visit.';
/** Opening the page again within this time is still the same visit. */
const SAME_VISIT_MS = 30 * 60_000;

/**
 * Remembers that somebody looked, and says when they last did before this visit. Null when that is not known: a first visit, or a
 * browser that keeps nothing.
 */
export function lastVisit(projectId: string, now = Date.now()): number | null {
  try {
    const stored = JSON.parse(window.localStorage.getItem(VISIT_KEY + projectId) ?? 'null') as { before: number | null; seen: number } | null;
    const before = !stored ? null : now - stored.seen < SAME_VISIT_MS ? stored.before : stored.seen;
    window.localStorage.setItem(VISIT_KEY + projectId, JSON.stringify({ before, seen: now }));
    return before;
  } catch {
    return null;
  }
}
