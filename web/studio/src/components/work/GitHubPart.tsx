import { whenWords } from '../../lib/workStatus';
import type { PullRequest } from '../../lib/types';

const STATE: Record<string, { text: string; look: string }> = {
  Open: { text: 'Open', look: 'bg-sky-100 text-sky-900' },
  Draft: { text: 'Draft', look: 'bg-slate-200 text-slate-800' },
  Merged: { text: 'Merged', look: 'bg-emerald-100 text-emerald-900' },
  Closed: { text: 'Closed, not merged', look: 'bg-amber-100 text-amber-900' },
};

const TESTS: Record<string, string> = {
  None: 'GitHub has no test results for it.',
  Running: 'Tests are running.',
  Passed: 'Tests passed.',
  Failed: 'Tests failed:',
};

/** The pull requests that name a piece of work, as GitHub describes them. */
export function GitHubPart({ pullRequests }: { pullRequests: PullRequest[] }) {
  return (
    <ul className="space-y-2">
      {pullRequests.map((entry) => (
        <li key={entry.url} className="rounded-xl border border-[var(--line)] bg-white px-4 py-3 text-sm">
          <div className="flex flex-wrap items-baseline gap-x-2 gap-y-1">
            <a className="min-w-0 break-words font-semibold text-[var(--signal)] hover:underline" href={entry.url} target="_blank" rel="noreferrer">
              #{entry.number}{entry.title ? ` ${entry.title}` : ''}
            </a>
            <span className={`rounded-full px-2 py-0.5 text-xs font-semibold ${STATE[entry.state]?.look ?? ''}`}>{STATE[entry.state]?.text ?? entry.state}</span>
          </div>
          <p className="mt-1">
            {TESTS[entry.tests] ?? entry.tests}{' '}
            {entry.failed.map((test, index) => (
              <span key={`${test.name}-${index}`}>
                {index > 0 ? ', ' : ''}
                {test.url ? <a className="font-semibold text-[var(--signal)] hover:underline" href={test.url} target="_blank" rel="noreferrer">{test.name}</a> : <strong>{test.name}</strong>}
              </span>
            ))}
          </p>
          <p className="mt-1 break-words text-xs text-[var(--muted)]">
            {entry.repository}
            {entry.branch ? <>, branch <span className="font-mono">{entry.branch}</span></> : null}, changed {whenWords(entry.updatedAt)}
          </p>
        </li>
      ))}
    </ul>
  );
}
