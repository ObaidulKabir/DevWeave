import type { ChangeSet, CodebaseTarget, PullRequest, SourceControlRules, WorkItem, WorkPackageStatus, Workthrough } from './types';

/** The parts of the Source control page, in order. Other pages link to them as /source-control#work. */
export const SOURCE_CONTROL_SECTIONS = [
  ['repositories', 'Repositories'],
  ['pins', 'Pinned commits'],
  ['work', 'Work in GitHub'],
  ['noticed', 'What DevWeave noticed'],
  ['integration', 'Integration'],
  ['controls', 'Agent controls'],
  ['setup', 'Set up'],
] as const;

/** What a person can record about a queued integration before deciding it. */
export const INTEGRATION_STAGES = ['Reviewed', 'Tested', 'Merged', 'Verified'] as const;
export const isDecided = (status: string) => ['Accepted', 'Rejected', 'Failed'].includes(status);

export function nextStage(status: string): string {
  const at = INTEGRATION_STAGES.findIndex((stage) => stage === status);
  return INTEGRATION_STAGES[at + 1] ?? 'Accept';
}

/** An address on github.com, or null. What agents wrote is checked first, so that it cannot lead anywhere else. */
export function gitHubRepository(provider: string, repositoryId: string): string | null {
  return provider.toLowerCase() === 'github' && /^(?!\.)[\w.-]+\/(?!\.\.?$)[\w.-]+$/.test(repositoryId) ? `https://github.com/${repositoryId}` : null;
}

export function gitHubCommit(provider: string, repositoryId: string, sha: string): string | null {
  const repository = gitHubRepository(provider, repositoryId);
  return repository && /^[0-9a-f]{7,64}$/i.test(sha) ? `${repository}/commit/${sha}` : null;
}

/** Only an ordinary web address becomes a link. */
export const webAddress = (url?: string | null): string | null => (url && /^https:\/\//i.test(url) ? url : null);

export interface PointerGroup {
  key: string;
  provider: string;
  repositoryId: string;
  /** The primary one first, then the newest. */
  pointers: CodebaseTarget[];
  retired: CodebaseTarget[];
  /** What an agent added and an Owner or Admin has to accept first. */
  waiting: CodebaseTarget[];
}

/** One entry for each repository, however its name was written. */
export function groupPointers(pointers: CodebaseTarget[]): PointerGroup[] {
  const groups = new Map<string, PointerGroup>();
  for (const pointer of pointers) {
    const key = `${pointer.provider}:${pointer.repositoryId}`.toLowerCase();
    const group = groups.get(key) ?? { key, provider: pointer.provider, repositoryId: pointer.repositoryId, pointers: [], retired: [], waiting: [] };
    (pointer.state === 'Retired' ? group.retired : pointer.state === 'Proposed' ? group.waiting : group.pointers).push(pointer);
    groups.set(key, group);
  }
  const newest = (a: CodebaseTarget, b: CodebaseTarget) => b.createdAt.localeCompare(a.createdAt);
  for (const group of groups.values()) {
    group.pointers.sort((a, b) => Number(b.isPrimary ?? false) - Number(a.isPrimary ?? false) || newest(a, b));
    group.retired.sort(newest);
    group.waiting.sort(newest);
  }
  return [...groups.values()].sort((a, b) => a.key.localeCompare(b.key));
}

/** The rules that need GitHub to tell about pushes. */
const ABOUT_PUSHES = ['LeaseBranch', 'LiveLease', 'LeaseScope', 'ChangeSetsFromGitHub'];
export const watchesPushes = (rules: SourceControlRules): boolean => rules.controls.some((control) => ABOUT_PUSHES.includes(control.control) && control.mode !== 'Off');

/** A commit that an agent reported and GitHub confirmed is there once, as the agent's: that is the one to integrate. */
export function withoutDoubles(changeSets: ChangeSet[]): ChangeSet[] {
  const confirmed = changeSets.filter((entry) => entry.onGitHub === 'Confirmed');
  return changeSets.filter((entry) => entry.origin !== 'GitHub' || !confirmed.some((report) => report.workPackageId === entry.workPackageId && entry.commitSha.toLowerCase().startsWith(report.commitSha.toLowerCase())));
}

/** A work package or a planned work item, with everything known about it on the git host. */
export interface WorkRow {
  id: string;
  key: string;
  title: string;
  packageId: string | null;
  /** The planned work items it stands for, so that a link to one of them finds it. */
  itemIds: string[];
  changeSets: ChangeSet[];
  report: Workthrough | null;
  pullRequests: PullRequest[];
  /** When something was last heard about it, in milliseconds. */
  at: number;
}

/**
 * Work that has something on the git host, the newest first. Agents report change sets and results on work packages. GitHub's pull
 * requests name planned work items. A package shows those of the items it delivers; the others stand on their own.
 */
export function workRows(packages: WorkPackageStatus[], changeSets: ChangeSet[], workItems: WorkItem[]): WorkRow[] {
  const rows: WorkRow[] = [];
  const add = (row: Omit<WorkRow, 'at'>) => {
    const times = [...row.changeSets.map((entry) => entry.recordedAt), ...(row.report ? [row.report.recordedAt] : []), ...row.pullRequests.map((entry) => entry.updatedAt)];
    if (times.length > 0) rows.push({ ...row, at: Math.max(...times.map((time) => Date.parse(time) || 0)) });
  };
  const itemById = new Map(workItems.map((item) => [item.id, item]));
  const covered = new Set<string>();
  for (const entry of packages) {
    const items = entry.workItemIds.flatMap((id) => itemById.get(id) ?? []);
    items.forEach((item) => covered.add(item.id));
    // One pull request can name several items of the same package.
    const pullRequests = new Map(items.flatMap((item) => item.pullRequests ?? []).map((pull) => [pull.url, pull]));
    add({
      id: entry.id, key: entry.key, title: entry.objective, packageId: entry.id, itemIds: items.map((item) => item.id),
      changeSets: changeSets.filter((changeSet) => changeSet.workPackageId === entry.id),
      report: entry.latestWorkthrough ?? null, pullRequests: [...pullRequests.values()],
    });
  }
  // The package list can be missing or older than the change sets. Nothing that was reported is left out.
  const known = new Set(packages.map((entry) => entry.id));
  for (const id of new Set(changeSets.map((entry) => entry.workPackageId))) {
    if (known.has(id)) continue;
    const own = changeSets.filter((entry) => entry.workPackageId === id);
    add({ id, key: own[0].packageKey ?? id.slice(0, 8), title: own[0].packageObjective ?? 'A work package that is no longer listed', packageId: id, itemIds: [], changeSets: own, report: null, pullRequests: [] });
  }
  for (const item of workItems) {
    if (!covered.has(item.id)) add({ id: item.id, key: item.key, title: item.title, packageId: null, itemIds: [item.id], changeSets: [], report: null, pullRequests: item.pullRequests ?? [] });
  }
  return rows.sort((a, b) => b.at - a.at);
}
