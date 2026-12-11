import { Link } from 'react-router-dom';
import { withoutDoubles, workRows } from '../../lib/sourceControl';
import type { ChangeSet, WorkItem, WorkPackageStatus } from '../../lib/types';
import { whenWords } from '../../lib/workStatus';
import { Panel } from '../Panel';
import { StateSentence } from '../StateBadge';
import { GitHubPart } from '../work/GitHubPart';
import { CommitLink, PullRequestLink } from './CommitLink';

const LINK = 'font-semibold text-[var(--signal)] hover:underline';

/** What agents reported and what GitHub says, one entry for each piece of work. */
export function WorkSection({ packages, changeSets, workItems, connected, nameOf }: {
  packages: WorkPackageStatus[];
  /** Null when they could not be read. */
  changeSets: ChangeSet[] | null;
  workItems: WorkItem[];
  /** Whether GitHub writes to this project. Null while that is not known. */
  connected: boolean | null;
  nameOf: (id?: string | null) => string;
}) {
  const rows = workRows(packages, withoutDoubles(changeSets ?? []), workItems);
  return (
    <Panel title="Work in GitHub" subtitle="Commits are what agents reported, unless it says that GitHub confirmed them. Pull requests and their tests come from GitHub itself.">
      {changeSets === null ? (
        <p className="px-5 pt-5 text-sm text-[var(--danger)]" role="alert">The reported commits could not be read. Reload the page to try again.</p>
      ) : null}
      {rows.length === 0 ? (
        <p className="px-5 py-8 text-sm text-[var(--muted)]">
          Nothing yet. A commit shows up when an agent reports one{connected === false ? (
            <>, and a pull request once you <Link className={LINK} to="/source-control#github">connect GitHub</Link>.</>
          ) : ', and a pull request when its branch names the work.'}
        </p>
      ) : (
        <ul className="divide-y divide-[var(--line)]">
          {rows.map((row) => (
            <li key={row.id} id={row.packageId ? `package-${row.packageId}` : undefined} className="scroll-mt-4 px-5 py-4 text-sm" aria-label={row.title}>
              {row.itemIds.map((id) => <span key={id} id={`item-${id}`} className="block scroll-mt-4" />)}
              <p className="break-words">
                {row.packageId ? <span className="font-mono text-xs text-[var(--muted)]">{row.key}</span> : <Link className={`font-mono text-xs ${LINK}`} to={`/work?item=${row.id}`}>{row.key}</Link>}{' '}
                <span className="font-semibold">{row.title}</span>
              </p>
              {row.report ? (
                <div className="mt-2 flex flex-wrap items-baseline gap-2">
                  <StateSentence text={row.report.kind === 'Blocked' ? 'Agent is blocked' : 'Agent says it works'} tone={row.report.kind === 'Blocked' ? 'warn' : 'info'} />
                  <span className="min-w-0 break-words">
                    {row.report.kind === 'Blocked' && row.report.blockedReason ? row.report.blockedReason : row.report.outcome}{' '}
                    <span className="text-[var(--muted)]">({nameOf(row.report.recordedBy)}, {whenWords(row.report.recordedAt)})</span>
                  </span>
                </div>
              ) : null}
              {row.changeSets.length > 0 ? (
                <ul className="mt-2 space-y-1">
                  {row.changeSets.map((entry) => (
                    <li key={entry.id} className="break-words">
                      Commit <CommitLink sha={entry.commitSha} href={entry.commitUrl} />
                      {entry.repositoryId ? ` in ${entry.repositoryId}` : ', in a repository this project does not list'}
                      {entry.pullRequestUrl ? <>, <PullRequestLink href={entry.pullRequestUrl} /></>
                        : entry.origin === 'GitHub' ? ', pushed to the branch of the lease'
                        : entry.providerRef ? <>, reported as <span className="break-all font-mono text-xs">{entry.providerRef}</span></> : null}
                      <span className="text-[var(--muted)]">, {whenWords(entry.recordedAt)}</span>
                      {entry.origin === 'GitHub' ? <span className="ml-2 rounded-full bg-teal-50 px-2 py-0.5 text-xs font-semibold text-[var(--signal)]">From GitHub</span>
                        : entry.onGitHub === 'Confirmed' ? <span className="ml-2 rounded-full bg-teal-50 px-2 py-0.5 text-xs font-semibold text-[var(--signal)]">Confirmed by GitHub</span>
                        : entry.onGitHub === 'NotSeen' ? <span className="ml-2 rounded-full bg-amber-50 px-2 py-0.5 text-xs font-semibold text-amber-800">Not seen on the lease’s branch</span> : null}
                      {entry.changedPaths.length > 0 ? (
                        <details className="text-xs text-[var(--muted)]">
                          <summary className="cursor-pointer">{entry.changedPaths.length} changed {entry.changedPaths.length === 1 ? 'file' : 'files'}</summary>
                          <ul className="mt-1 space-y-0.5 font-mono">{entry.changedPaths.map((path, index) => <li key={`${index}-${path}`} className="break-all">{path}</li>)}</ul>
                        </details>
                      ) : null}
                    </li>
                  ))}
                </ul>
              ) : null}
              {row.pullRequests.length > 0 ? <div className="mt-3"><GitHubPart pullRequests={row.pullRequests} /></div> : null}
            </li>
          ))}
        </ul>
      )}
    </Panel>
  );
}
