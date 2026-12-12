import type { TestResult } from '../lib/types';

/** What the agent says it did, in its own words first and the numbers after. */
export function EvidenceSaid({ result }: { result: TestResult }) {
  const counts = [`${result.passed} passed`, `${result.failed} failed`, result.skipped > 0 ? `${result.skipped} skipped` : ''].filter(Boolean).join(', ');
  return (
    <div className="mt-2 max-w-2xl space-y-1 text-sm">
      <p><span className="font-semibold">Checked:</span> {result.checked}</p>
      <p><span className="font-semibold">Happened:</span> {result.happened}</p>
      <p><span className="font-semibold">Not checked:</span> {result.notChecked}</p>
      <p className="text-xs text-[var(--muted)]">
        {counts}
        {result.commitSha ? ` · commit ${result.commitSha.slice(0, 7)}` : ''}
        {result.runUrl ? <> · <a className="font-semibold text-[var(--signal)] hover:underline" href={result.runUrl} target="_blank" rel="noreferrer">See the run ↗</a></> : null}
      </p>
    </div>
  );
}
