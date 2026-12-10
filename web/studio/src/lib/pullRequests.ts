import type { PullRequest } from './types';

/** Says in a sentence what GitHub knows about a piece of work, next to what the agent says about it. */

export interface GitHubNews {
  tone: 'attention' | 'active' | 'calm' | 'good';
  /** A few words for the list, or null when there is nothing to say there. */
  short: string | null;
  explain: string;
}

/** What to write in a branch name or title. A key that is only letters is an ordinary word too, so it goes in brackets. */
export const workMark = (key: string) => (/^\p{L}+$/u.test(key) ? `[${key}]` : key);

/**
 * Where a pull request has to name a piece of work. Titles count only where the project lets DevWeave read them, and git allows
 * no brackets in a branch name, so a key that is only letters can only be named in a title. Null when nothing can name it.
 */
export function whereToName(key: string, readsTitles: boolean): string | null {
  const brackets = workMark(key) !== key;
  if (brackets) return readsTitles ? 'its title' : null;
  return readsTitles ? 'its branch name or its title' : 'its branch name';
}

const isOpen = (pullRequest: PullRequest) => pullRequest.state === 'Open' || pullRequest.state === 'Draft';

/** The pull request that counts: one that needs something first, then an open one, then a merged one. They come in that order. */
export function currentPullRequest(pullRequests: PullRequest[]): PullRequest | null {
  return pullRequests.find((entry) => isOpen(entry) && entry.tests === 'Failed') ?? pullRequests[0] ?? null;
}

/** A pull request in a few words: "PR #42, tests pass". */
export function pullRequestInShort({ number, state, tests }: PullRequest): string {
  const said = { None: 'no tests', Running: 'tests are running', Passed: 'tests pass', Failed: 'tests failed' }[tests];
  if (state === 'Merged') return `PR #${number}, merged${tests === 'Failed' ? ', tests failed' : ''}`;
  if (state === 'Closed') return `PR #${number}, closed without merging`;
  return `PR #${number}, ${state === 'Draft' ? 'draft, ' : ''}${said}`;
}

export function describeGitHub(pullRequests: PullRequest[]): GitHubNews | null {
  const current = currentPullRequest(pullRequests);
  if (!current) return null;
  const names = current.failed.map((test) => test.name);
  const failed = names.slice(0, 3).join(', ') + (names.length > 3 ? ` and ${names.length - 3} more` : '');
  if (current.state === 'Merged') {
    return current.tests === 'Failed'
      ? { tone: 'attention', short: 'merged, tests failed', explain: `It was merged on GitHub although these tests failed: ${failed}.` }
      : { tone: 'good', short: 'merged', explain: current.tests === 'Passed' ? 'Its tests passed on GitHub, and it is merged.' : 'It is merged on GitHub.' };
  }
  if (current.state === 'Closed') return { tone: 'attention', short: 'closed on GitHub', explain: 'Its pull request was closed on GitHub without being merged.' };
  const draft = current.state === 'Draft' ? ' It is marked as a draft there.' : '';
  switch (current.tests) {
    case 'Failed':
      return { tone: 'attention', short: 'tests failed', explain: `Tests failed on GitHub: ${failed}.${draft}` };
    case 'Running':
      return { tone: 'active', short: 'tests are running', explain: `Its tests are still running on GitHub.${draft}` };
    case 'Passed':
      return { tone: 'calm', short: 'not merged yet', explain: `Its tests passed on GitHub. It is not merged yet.${draft}` };
    default:
      return { tone: 'calm', short: 'not merged yet', explain: `Its pull request is open on GitHub, without any test results.${draft}` };
  }
}
