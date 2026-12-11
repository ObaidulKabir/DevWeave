import type { SourceControlFinding } from '../../lib/types';
import { whenWords } from '../../lib/workStatus';
import { StateSentence } from '../StateBadge';
import { CommitLink } from './CommitLink';

const OUTCOMES: Record<string, { text: string; tone: 'warn' | 'info' }> = {
  Flagged: { text: 'Breaks a rule', tone: 'warn' },
  Unknown: { text: 'Cannot tell', tone: 'info' },
  Blocked: { text: 'Stopped', tone: 'warn' },
};

/** What DevWeave noticed about pushes while a rule was on. Nothing was stopped: it is for people and the agent to look at. */
export function FindingList({ findings, nameOf }: { findings: SourceControlFinding[]; nameOf: (id?: string | null) => string }) {
  return (
    <ul aria-label="What DevWeave noticed" className="space-y-2">
      {findings.map((entry) => (
        <li key={entry.id} className="rounded-xl border border-[var(--line)] bg-white/70 px-4 py-3 text-sm" aria-label={`${entry.controlName}, ${entry.branch}`}>
          <div className="flex flex-wrap items-baseline gap-2">
            <StateSentence text={OUTCOMES[entry.outcome]?.text ?? entry.outcome} tone={OUTCOMES[entry.outcome]?.tone ?? 'info'} />
            <span className="font-semibold">{entry.controlName}</span>
          </div>
          <p className="mt-1 break-words">{entry.says}</p>
          <p className="mt-1 break-words text-xs text-[var(--muted)]">
            <span className="font-mono">{entry.branch}</span> in {entry.repository}, commit <CommitLink sha={entry.commitSha} href={entry.commitUrl} />
            {entry.agentId ? `, leased by ${nameOf(entry.agentId)}` : ''}, {whenWords(entry.seenAt)}
          </p>
        </li>
      ))}
    </ul>
  );
}
