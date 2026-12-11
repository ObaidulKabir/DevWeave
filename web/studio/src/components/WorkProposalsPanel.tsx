import { useCallback, useEffect, useState } from 'react';
import { apiFetch } from '../lib/api';
import { useTemplates } from '../lib/catalogue';
import { useWorkspace } from '../workspace/WorkspaceContext';
import { Deciders } from './Deciders';
import { KnowledgeKindMark } from './KnowledgeKindMark';

export interface WorkProposal {
  id: string;
  knowledgeItemId: string;
  revisionId: string;
  key: string;
  title: string;
  description: string;
  dependsOnWorkItemIds: string[];
  status: string;
  proposedBy: string;
  decisionNote?: string | null;
}

/**
 * Work that an agent proposed against a reviewed requirement. A person turns each into real, claimable work with one
 * click (it is linked to the reviewed revision and wired to its dependencies), or rejects it with a reason.
 */
export function WorkProposalsPanel() {
  const { tenantId, project, live, busy, run, knowledge, workItems, refresh } = useWorkspace();
  const templates = useTemplates();
  const [proposals, setProposals] = useState<WorkProposal[]>([]);
  const [notes, setNotes] = useState<Record<string, string>>({});
  const [failed, setFailed] = useState(false);
  const base = tenantId && project ? `/tenants/${tenantId}/projects/${project.id}/plan/work-proposals` : null;

  const load = useCallback(async () => {
    if (!live || !base) {
      setProposals([]);
      return;
    }
    try {
      setProposals(await apiFetch<WorkProposal[]>(base));
      setFailed(false);
    } catch {
      setFailed(true);
    }
  }, [live, base]);

  useEffect(() => {
    void load();
  }, [load]);

  async function decide(proposal: WorkProposal, accept: boolean) {
    if (!base) return;
    const note = (notes[proposal.id] ?? '').trim();
    const result = await run(() =>
      apiFetch<{ workItemId: string | null }>(`${base}/${proposal.id}/decide`, {
        method: 'POST',
        body: JSON.stringify({ accept, note: note || null }),
      }),
    );
    if (result) {
      await load();
      if (accept) await refresh();
    }
  }

  const open = proposals.filter((proposal) => proposal.status === 'Proposed');
  if (!live || (open.length === 0 && !failed)) return null;

  const itemOf = (id: string) => knowledge.find((item) => item.id === id);
  const workKey = (id: string) => workItems.find((item) => item.id === id)?.key ?? id.slice(0, 8);

  return (
    <section className="panel rounded-2xl p-5" aria-labelledby="work-proposals-title">
      <p className="text-[11px] font-semibold uppercase tracking-[0.18em] text-amber-700">Awaiting your decision</p>
      <h2 id="work-proposals-title" className="font-display mt-2 text-xl font-bold">
        Work proposed by agents ({open.length})
      </h2>
      <p className="mt-1 max-w-3xl text-sm text-[var(--muted)]">
        Creating one adds it to the work list, links it to the reviewed requirement and makes it claimable once what it
        waits for is done. Nothing here is claimable until you create it.
      </p>
      {failed ? (
        <p role="alert" className="mt-3 text-sm text-rose-800">The proposed work could not be loaded. Check the API and your project access.</p>
      ) : null}
      <ul className="mt-4 space-y-3">
        {open.map((proposal) => {
          const basis = itemOf(proposal.knowledgeItemId);
          const stale = basis ? basis.currentRevisionId !== proposal.revisionId || basis.reviewState !== 'Reviewed' : false;
          const blocked = !live || busy || stale;
          return (
            <li key={proposal.id} className="rounded-lg border border-[var(--line)] bg-white p-3 text-sm">
              <p className="font-semibold">
                {proposal.key} · {proposal.title}
              </p>
              <p className="mt-1 text-xs text-[var(--muted)]">
                Delivers {basis ? `${basis.key} · ${basis.title}` : proposal.knowledgeItemId.slice(0, 8)}
                {proposal.dependsOnWorkItemIds.length > 0
                  ? ` · waits for ${proposal.dependsOnWorkItemIds.map(workKey).join(', ')}`
                  : ' · no dependencies, claimable immediately'}
              </p>
              {basis ? (
                <p className="mt-1">
                  <KnowledgeKindMark typeId={basis.typeId} templates={templates} />
                </p>
              ) : null}
              <p className="mt-2 whitespace-pre-wrap text-xs text-[var(--ink-soft)]">{proposal.description}</p>
              <label className="mt-3 block text-xs font-semibold">
                Reason (optional, kept on the proposal)
                <input
                  className="field mt-1 w-full"
                  value={notes[proposal.id] ?? ''}
                  maxLength={2000}
                  onChange={(event) => setNotes({ ...notes, [proposal.id]: event.target.value })}
                  placeholder="Why you create or reject it"
                />
              </label>
              <Deciders>
                <div className="mt-3 flex flex-wrap items-center gap-2">
                  <button
                    className="rounded-lg border border-teal-700 px-3 py-2 text-xs font-semibold text-teal-800 disabled:opacity-50"
                    disabled={blocked}
                    onClick={() => decide(proposal, true)}
                  >
                    Create work item
                  </button>
                  <button
                    className="rounded-lg border border-[var(--line)] px-3 py-2 text-xs font-semibold disabled:opacity-50"
                    disabled={!live || busy}
                    onClick={() => decide(proposal, false)}
                  >
                    Reject
                  </button>
                </div>
              </Deciders>
              {stale ? (
                <p className="mt-2 text-xs text-amber-800">
                  The requirement was revised after this work was proposed, so it can only be rejected. The agent can propose it again.
                </p>
              ) : null}
            </li>
          );
        })}
      </ul>
    </section>
  );
}
