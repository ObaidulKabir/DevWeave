import type { TestResult } from '../lib/types';
import { useState } from 'react';
import { ConfirmDialog } from '../components/ConfirmDialog';
import { EmptyState, Panel } from '../components/Panel';
import { StateBadge } from '../components/StateBadge';
import { MetaLine } from '../components/MetaLine';
import { apiFetch } from '../lib/api';
import type { EvidenceItem } from '../lib/types';
import { useWorkspace } from '../workspace/WorkspaceContext';

export function EvidencePage() {
  const { tenantId, live, busy, run, evidence, setEvidence } = useWorkspace();
  const [reviewTarget, setReviewTarget] = useState<EvidenceItem | null>(null);

  async function acceptEvidence() {
    if (!tenantId || !reviewTarget) return;
    const updated = await run(() =>
      apiFetch<EvidenceItem>(`/tenants/${tenantId}/evidence/${reviewTarget.id}/review`, {
        method: 'POST',
        body: JSON.stringify({
          state: 'Accepted',
          reviewer: '00000000-0000-0000-0000-000000000000',
        }),
      }),
    );
    setReviewTarget(null);
    if (updated) {
      setEvidence((current) => current.map((item) => (item.id === updated.id ? updated : item)));
    }
  }

  return (
    <>
        <Panel title="Evidence review" subtitle="Accepted evidence verifies a claim only while its criterion pin matches that item's current revision. A newer revision makes the pin stale (PRO-005, UI-03).">
        {evidence.length === 0 ? (
          <EmptyState label="No evidence records loaded." />
        ) : (
          <div className="divide-y divide-[var(--line)]">
            {evidence.map((item) => (
              <div key={item.id} className="flex flex-wrap items-start justify-between gap-4 px-5 py-4">
                <div>
                  <div className="flex flex-wrap items-center gap-2">
                    <p className="text-sm font-semibold">{item.testResult ? (item.testResult.succeeded ? 'Tests passed' : 'Tests failed') : item.type}</p>
                    <StateBadge value={item.reviewState} />
                  </div>
                  <p className="mt-2 text-xs text-[var(--muted)]">{item.relatedCriterion}</p>
                  {item.testResult ? <Said result={item.testResult} /> : null}
                  {item.criterionRevisionId ? (
                    <p className="mt-1 text-[11px] text-[var(--muted)]">
                      pinned revision {item.criterionRevisionId.slice(0, 8)}
                    </p>
                  ) : null}
                  <MetaLine source={item.integrityHash} updatedAt={item.recordedAt} />
                </div>
                <button
                  className="btn btn-ghost"
                  disabled={!live || busy || item.reviewState === 'Accepted'}
                  onClick={() => setReviewTarget(item)}
                >
                  Accept evidence
                </button>
              </div>
            ))}
          </div>
        )}
      </Panel>

      <ConfirmDialog
        open={Boolean(reviewTarget)}
        title="Accept this evidence?"
        body="Confirm acceptance. This audited review (UI-03/UI-06) qualifies claims for verification; it is not delivery approval. Reported evidence stays distinct from verified state (PRO-005)."
        confirmLabel="Accept"
        busy={busy}
        onCancel={() => setReviewTarget(null)}
        onConfirm={acceptEvidence}
      />
    </>
  );
}

/** What the agent says it did, in its own words first and the numbers after. */
function Said({ result }: { result: TestResult }) {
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
