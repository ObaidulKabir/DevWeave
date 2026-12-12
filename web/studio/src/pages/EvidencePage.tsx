import { useState } from 'react';
import { Link } from 'react-router-dom';
import { ConfirmDialog } from '../components/ConfirmDialog';
import { EvidenceSaid } from '../components/EvidenceSaid';
import { EmptyState, Panel } from '../components/Panel';
import { StateBadge } from '../components/StateBadge';
import { MetaLine } from '../components/MetaLine';
import { apiFetch } from '../lib/api';
import type { EvidenceItem } from '../lib/types';
import { useWorkspace } from '../workspace/WorkspaceContext';

export function EvidencePage() {
  const { tenantId, live, busy, run, evidence, setEvidence, knowledge } = useWorkspace();
  // Accepted proof of a criterion that was changed afterwards: it proves the old text, so it counts for nothing now.
  const outdated = evidence.filter((record) => {
    const current = knowledge?.find((item) => item.id === record.criterionItemId)?.currentRevisionId;
    return record.reviewState === 'Accepted' && Boolean(current && record.criterionRevisionId && current !== record.criterionRevisionId);
  });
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
      setEvidence((current) => current.map((item) => (item.id === updated.id ? { ...updated, gitHub: item.gitHub } : item)));
    }
  }

  return (
    <>
      {outdated.length > 0 ? (
        <Panel title={`Proof for an older text (${outdated.length})`} subtitle="Its criterion changed after it was accepted, so it proves nothing about the new text. Ask an agent to check the work again.">
          <ul className="divide-y divide-[var(--line)]" aria-label="Proof for an older text">
            {outdated.map((record) => (
              <li key={record.id} className="px-5 py-3 text-sm">
                <p className="break-words font-semibold">{record.relatedCriterion}</p>
                {record.testResult ? <Link className="text-xs font-semibold text-[var(--signal)] hover:underline" to={`/work?item=${record.testResult.workItemId}`}>Look at the work</Link> : null}
              </li>
            ))}
          </ul>
        </Panel>
      ) : null}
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
                  {item.testResult ? <EvidenceSaid result={item.testResult} gitHub={item.gitHub} /> : null}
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
