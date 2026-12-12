import type { EvidenceItem, TestResult } from '../lib/types';

/** What the agent says it did, in its own words first and the numbers after. */
export function EvidenceSaid({ result, gitHub }: { result: TestResult; gitHub?: EvidenceItem['gitHub'] }) {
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
      {gitHub ? <p className={`text-xs ${disagrees(result, gitHub) ? 'font-semibold text-amber-900' : 'text-[var(--muted)]'}`}>{gitHubWords(result, gitHub)}</p> : null}
    </div>
  );
}

const disagrees = (result: TestResult, gitHub: NonNullable<EvidenceItem['gitHub']>) =>
  (gitHub.state === 'Passed' && !result.succeeded) || (gitHub.state === 'Failed' && result.succeeded);

/** GitHub only adds to what the agent said. It never accepts it. */
function gitHubWords(result: TestResult, gitHub: NonNullable<EvidenceItem['gitHub']>): string {
  if (gitHub.state === 'Running') return 'GitHub’s tests of this commit are still running.';
  if (gitHub.state === 'NotReported') return result.commitSha?.length === 40 ? 'GitHub has not reported on this commit.' : 'The full commit id is missing, so GitHub’s result cannot be looked up.';
  const failed = gitHub.failed.length > 0 ? `: ${gitHub.failed.join(', ')}` : '';
  return `GitHub ${disagrees(result, gitHub) ? 'disagrees' : 'agrees'}: its tests ${gitHub.state === 'Passed' ? 'passed' : `failed${failed}`}.`;
}
