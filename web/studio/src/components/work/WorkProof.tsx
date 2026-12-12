import { useEffect, useState } from 'react';
import { apiFetch } from '../../lib/api';
import type { EvidenceItem, KnowledgeItem, KnowledgeRevision } from '../../lib/types';
import { useWorkspace } from '../../workspace/WorkspaceContext';
import { ConfirmDialog } from '../ConfirmDialog';
import { EvidenceSaid } from '../EvidenceSaid';

interface Criterion {
  itemId: string;
  key: string;
  statement: string;
  requirement: string;
}

interface Pinned {
  basis: KnowledgeItem;
  revisionId: string;
}

function criteriaIn(content: unknown): { key: string; statement: string }[] {
  const list = content && typeof content === 'object' ? (content as { acceptanceCriteria?: unknown }).acceptanceCriteria : null;
  return Array.isArray(list)
    ? list.flatMap((entry) => (entry && typeof entry.id === 'string' && typeof entry.statement === 'string' ? [{ key: entry.id, statement: entry.statement }] : []))
    : [];
}

/**
 * The proof of a piece of work (ADR-005): each acceptance criterion of what it builds, what the agent says it checked, and the
 * decision of an Owner or Admin. It is shown and never required. Proof for an older text of a criterion counts for nothing.
 */
export function WorkProof({ workItemId, pinned }: { workItemId: string; pinned: Pinned[] }) {
  const { tenantId, project, live, busy, run, evidence, setEvidence } = useWorkspace();
  const [criteria, setCriteria] = useState<Criterion[] | null>(null);
  const [asking, setAsking] = useState<{ record: EvidenceItem; state: 'Accepted' | 'Rejected' } | null>(null);
  const decides = project?.mayManage !== false;
  const which = pinned.map((entry) => `${entry.basis.id}:${entry.revisionId}`).join();

  useEffect(() => {
    if (!live || !tenantId) return;
    let cancelled = false;
    setCriteria(null);
    void Promise.all(pinned.map(async ({ basis, revisionId }) => {
      const revisions = await apiFetch<KnowledgeRevision[]>(`/tenants/${tenantId}/knowledge/${basis.id}/revisions`).catch(() => []);
      const raw = (Array.isArray(revisions) ? revisions : []).find((revision) => revision.id === revisionId)?.content;
      let content: unknown = null;
      try {
        content = raw ? JSON.parse(raw) : null;
      } catch {
        content = null;
      }
      return criteriaIn(content).map((entry) => ({ ...entry, itemId: basis.id, requirement: basis.key }));
    })).then((lists) => !cancelled && setCriteria(lists.flat()));
    return () => {
      cancelled = true;
    };
    // `which` names the pinned revisions; the list itself is new on every render.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [live, tenantId, which]);

  async function decide() {
    if (!tenantId || !asking) return;
    const updated = await run(() => apiFetch<EvidenceItem>(`/tenants/${tenantId}/evidence/${asking.record.id}/review`, {
      method: 'POST',
      body: JSON.stringify({ state: asking.state, reviewer: '00000000-0000-0000-0000-000000000000' }),
    }));
    setAsking(null);
    if (updated) setEvidence((current) => current.map((item) => (item.id === updated.id ? { ...updated, gitHub: item.gitHub } : item)));
  }

  if (!live || !criteria || criteria.length === 0) return null;
  const mine = (evidence ?? []).filter((record) => record.testResult?.workItemId === workItemId);
  const of = (entry: Criterion) => mine.filter((record) => record.criterionItemId === entry.itemId && record.testResult!.criterionKey.toLowerCase() === entry.key.toLowerCase());
  const older = (record: EvidenceItem) => pinned.some((entry) => entry.basis.id === record.criterionItemId && entry.basis.currentRevisionId && entry.basis.currentRevisionId !== record.criterionRevisionId);
  const without = criteria.filter((entry) => of(entry).length === 0);
  const proven = criteria.filter((entry) => of(entry).some((record) => record.reviewState === 'Accepted' && !older(record))).length;

  return (
    <section className="mt-5" aria-labelledby="proof-title">
      <h4 id="proof-title" className="text-[11px] font-semibold uppercase tracking-wide text-[var(--muted)]">Proof</h4>
      <p className="mt-1 text-sm">{proven} of {criteria.length} {criteria.length === 1 ? 'criterion has' : 'criteria have'} accepted proof.</p>
      <ul className="mt-2 space-y-3">
        {/* What each criterion says is listed above under What it delivers; here only those with something recorded. */}
        {criteria.filter((entry) => of(entry).length > 0).map((entry) => (
          <li key={`${entry.itemId}-${entry.key}`} className="rounded-xl bg-[var(--paper)] px-4 py-3 text-sm">
            <p className="break-words"><span className="mr-2 font-mono text-xs text-[var(--muted)]">{entry.requirement} {entry.key}</span>{entry.statement}</p>
            {of(entry).map((record) => (
              <div key={record.id} className="mt-2 rounded-lg border border-[var(--line)] bg-white px-3 py-2">
                <p className="text-sm font-semibold">
                  {record.testResult!.succeeded ? 'Tests passed' : 'Tests failed'}
                  <span className="ml-2 text-xs font-normal text-[var(--muted)]">{record.reviewState === 'Unreviewed' ? 'Waiting to be accepted' : record.reviewState}</span>
                  {older(record) ? <span className="ml-2 text-xs font-semibold text-amber-800">For an older text</span> : null}
                </p>
                <EvidenceSaid result={record.testResult!} gitHub={record.gitHub} />
                {decides && record.reviewState === 'Unreviewed' ? (
                  <div className="mt-2 flex flex-wrap gap-2">
                    <button type="button" className="btn btn-primary text-xs" disabled={busy} onClick={() => setAsking({ record, state: 'Accepted' })}>Accept proof…</button>
                    <button type="button" className="btn btn-ghost text-xs" disabled={busy} onClick={() => setAsking({ record, state: 'Rejected' })}>Refuse proof…</button>
                  </div>
                ) : null}
              </div>
            ))}
          </li>
        ))}
      </ul>
      {without.length > 0 ? (
        <p className="mt-2 text-xs text-[var(--muted)]">No proof recorded yet for {without.map((entry) => `${entry.requirement} ${entry.key}`).join(', ')}.</p>
      ) : null}
      <ConfirmDialog
        open={Boolean(asking)}
        title={asking?.state === 'Rejected' ? 'Refuse this proof?' : 'Accept this proof?'}
        body={asking?.state === 'Rejected'
          ? 'It stays on record as refused and counts as no proof. It does not change the work.'
          : 'It counts as proof for this criterion until the criterion changes. It does not check or approve the work.'}
        confirmLabel={asking?.state === 'Rejected' ? 'Refuse' : 'Accept'}
        busy={busy}
        onCancel={() => setAsking(null)}
        onConfirm={() => void decide()}
      />
    </section>
  );
}
