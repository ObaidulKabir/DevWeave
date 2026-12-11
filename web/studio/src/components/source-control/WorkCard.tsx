import { Link } from 'react-router-dom';
import { isDecided } from '../../lib/sourceControl';
import { FLOW_STEPS, type WorkFlow } from '../../lib/workFlow';
import { whenWords } from '../../lib/workStatus';
import { Deciders } from '../Deciders';
import { GitHubPart } from '../work/GitHubPart';
import { CommitLink, PullRequestLink } from './CommitLink';
import { FindingList } from './FindingList';
import { IntegrationDecision, IntegrationSummary } from './IntegrationStep';

const MARK = {
  done: { look: 'bg-emerald-100 text-emerald-900', sign: '✓', word: 'done' },
  problem: { look: 'bg-amber-100 text-amber-900', sign: '!', word: 'needs a look' },
  open: { look: 'border border-[var(--line)] bg-white text-[var(--muted)]', sign: '', word: 'not yet' },
} as const;

/** Everything about one piece of work on its way to the main branch, with what a person can do about it. */
export function WorkCard({ flow, base, nameOf, onChanged }: {
  flow: WorkFlow;
  base: string;
  nameOf: (id?: string | null) => string;
  onChanged: () => Promise<void>;
}) {
  const { row, asks, merges, findings, steps } = flow;
  const waiting = asks.filter((item) => !isDecided(item.status));
  const decided = asks.filter((item) => isDecided(item.status));
  const details = row.changeSets.length + row.pullRequests.length + decided.length + (row.report ? 1 : 0);
  // What the reader should see without opening anything: that something is wrong.
  const loud = flow.group === 'you' ? findings.filter((entry) => entry.outcome !== 'Unknown') : [];
  const quiet = findings.filter((entry) => !loud.includes(entry));
  // The four steps and what is shown below say most of it already. Only the rest is spelled out.
  const missing = (pull: (typeof merges)[number]) => pull.asks.filter((ask) => !ask.met && ask.ask !== 'Reported' && !(ask.ask === 'KeepsToRules' && loud.length > 0) && !(ask.ask === 'Accepted' && decided.length === 0));

  return (
    <li id={row.packageId ? `package-${row.packageId}` : undefined} aria-label={row.title} className="panel scroll-mt-4 rounded-2xl px-5 py-4 text-sm">
      {row.itemIds.map((id) => <span key={id} id={`item-${id}`} className="block scroll-mt-4" />)}
      <div className="flex flex-wrap items-start justify-between gap-x-6 gap-y-3">
        <div className="min-w-0 max-w-2xl">
          <p className="break-words">
            <span className="text-base font-semibold">{row.title}</span>{' '}
            {row.packageId ? null : <Link className="font-mono text-xs font-semibold text-[var(--signal)] hover:underline" to={`/work?item=${row.id}`}>{row.key}</Link>}
          </p>
          <p className={`mt-1 break-words ${flow.group === 'you' ? 'font-semibold text-amber-900' : 'text-[var(--muted)]'}`}>{flow.says}</p>
        </div>
        <ol aria-label="How far it is" className="flex flex-wrap gap-x-4 gap-y-2">
          {FLOW_STEPS.map(([step, name]) => (
            <li key={step} className="flex items-center gap-1.5 text-xs">
              <span aria-hidden="true" className={`flex h-5 w-5 items-center justify-center rounded-full font-bold ${MARK[steps[step]].look}`}>{MARK[steps[step]].sign}</span>
              <span className={steps[step] === 'open' ? 'text-[var(--muted)]' : 'font-semibold'}>{name}<span className="sr-only">: {MARK[steps[step]].word}</span></span>
            </li>
          ))}
        </ol>
      </div>

      {merges.map((pull) => (
        <div key={pull.url} className="mt-3 rounded-xl bg-[var(--paper)] px-4 py-3">
          <p className="break-words">
            <a className="font-semibold text-[var(--signal)] hover:underline" href={pull.url} target="_blank" rel="noreferrer">Pull request #{pull.number}</a> in {pull.repository}
            {pull.draft ? ', still a draft' : ''}{pull.ready ? ', has everything DevWeave asks for.' : missing(pull).length > 0 ? ', cannot be merged yet:' : ', is not ready to merge yet.'}
          </p>
          {missing(pull).length === 0 ? null : (
            <ul className="mt-1 list-disc space-y-0.5 pl-5">{missing(pull).map((ask) => <li key={ask.ask} className="break-words">{ask.says}</li>)}</ul>
          )}
        </div>
      ))}

      {waiting.map((item) => (
        <section key={item.id} aria-label="Asked to integrate" className="mt-3 rounded-xl border border-amber-200 bg-amber-50/60 px-4 py-3">
          <IntegrationSummary item={item} titled={false} />
          <Deciders instead="An Owner or Admin records the next step."><IntegrationDecision item={item} base={base} onChanged={onChanged} /></Deciders>
        </section>
      ))}
      {loud.length > 0 ? <div className="mt-3"><FindingList findings={loud} nameOf={nameOf} /></div> : null}

      {details + quiet.length > 0 ? (
        <details className="mt-3">
          <summary className="cursor-pointer text-xs font-semibold text-[var(--signal)]">Commits, pull requests and what was decided</summary>
          <div className="mt-3 space-y-3">
            {row.report ? (
              <p className="break-words">
                <span className="font-semibold">{nameOf(row.report.recordedBy)} {row.report.kind === 'Blocked' ? 'is stuck' : 'says it works'}:</span>{' '}
                {row.report.kind === 'Blocked' && row.report.blockedReason ? row.report.blockedReason : row.report.outcome} <span className="text-[var(--muted)]">({whenWords(row.report.recordedAt)})</span>
              </p>
            ) : null}
            {row.changeSets.length > 0 ? (
              <ul className="space-y-1">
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
            {row.pullRequests.length > 0 ? <GitHubPart pullRequests={row.pullRequests} /> : null}
            {decided.map((item) => <IntegrationSummary key={item.id} item={item} titled={false} />)}
            {quiet.length > 0 ? <FindingList findings={quiet} nameOf={nameOf} /> : null}
          </div>
        </details>
      ) : null}
    </li>
  );
}
