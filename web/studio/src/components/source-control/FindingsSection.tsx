import { Link } from 'react-router-dom';
import type { SourceControlFinding } from '../../lib/types';
import { whenWords } from '../../lib/workStatus';
import { Panel } from '../Panel';
import { StateSentence } from '../StateBadge';
import { CommitLink } from './CommitLink';

const OUTCOMES: Record<string, { text: string; tone: 'warn' | 'info' }> = {
  Flagged: { text: 'Breaks a rule', tone: 'warn' },
  Unknown: { text: 'Cannot tell', tone: 'info' },
  Blocked: { text: 'Stopped', tone: 'warn' },
};

/** What DevWeave noticed about pushes while a rule was on, the newest first. */
export function FindingsSection({ findings, watching, nameOf }: {
  /** Null when they could not be read. */
  findings: SourceControlFinding[] | null;
  /** Whether a rule about pushes is on. Null while that is not known. */
  watching: boolean | null;
  nameOf: (id?: string | null) => string;
}) {
  const link = <Link className="font-semibold text-[var(--signal)] hover:underline" to="/source-control#controls">Agent controls</Link>;
  return (
    <Panel title="What DevWeave noticed" subtitle="Pushes that do not keep to your rules. Nothing was stopped: this is for you and the agent to look at.">
      {findings === null ? (
        <p className="px-5 py-5 text-sm text-[var(--danger)]" role="alert">What was noticed could not be read. Reload the page to try again.</p>
      ) : findings.length === 0 ? (
        <p className="px-5 py-8 text-sm text-[var(--muted)]">{watching === false ? <>No rule about pushes is on. You choose them under {link}.</> : 'Nothing so far.'}</p>
      ) : (
        <ul className="divide-y divide-[var(--line)]">
          {findings.map((entry) => (
            <li key={entry.id} className="px-5 py-4 text-sm" aria-label={`${entry.controlName}, ${entry.branch}`}>
              <div className="flex flex-wrap items-baseline gap-2">
                <StateSentence text={OUTCOMES[entry.outcome]?.text ?? entry.outcome} tone={OUTCOMES[entry.outcome]?.tone ?? 'info'} />
                <span className="font-semibold">{entry.controlName}</span>
              </div>
              <p className="mt-1 break-words">{entry.says}</p>
              <p className="mt-1 break-words text-xs text-[var(--muted)]">
                <span className="font-mono">{entry.branch}</span> in {entry.repository}, commit <CommitLink sha={entry.commitSha} href={entry.commitUrl} />
                {entry.workPackageId ? <>, for <Link className="font-semibold text-[var(--signal)] hover:underline" to={`/source-control#package-${entry.workPackageId}`}>{entry.packageKey ?? 'a work package'}</Link></> : null}
                {entry.agentId ? `, leased by ${nameOf(entry.agentId)}` : ''}, {whenWords(entry.seenAt)}
              </p>
            </li>
          ))}
        </ul>
      )}
    </Panel>
  );
}
