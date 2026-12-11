import { Deciders } from './Deciders';
import { useCallback, useEffect, useState } from 'react';
import { Link } from 'react-router-dom';
import { apiFetch } from '../lib/api';
import { relationWords, useRelationPhrases, useRelationTypes } from '../lib/catalogue';
import { describeDetails } from '../lib/relations';
import { useWorkspace } from '../workspace/WorkspaceContext';

export interface RelationProposal {
  id: string;
  relationTypeCode: string;
  reads: string;
  sourceItemId: string;
  sourceKey: string;
  targetItemId: string;
  targetKey: string;
  rationale: string;
  details?: Record<string, unknown> | null;
  /** The relationship this one would correct, as it reads now. */
  replaces?: {
    id: string;
    relationTypeCode: string;
    reads: string;
    rationale?: string | null;
    details?: Record<string, unknown> | null;
    status: string;
  } | null;
  status: string;
}

/**
 * Relations agents proposed between items that already exist. A person decides about each one; accepting records the
 * relation with the agent's reason, and ends the one it corrects.
 */
export function RelationProposalsPanel() {
  const { tenantId, project, live, busy, run, knowledge, refresh } = useWorkspace();
  const types = useRelationTypes();
  const phrases = useRelationPhrases();
  const [proposals, setProposals] = useState<RelationProposal[]>([]);
  const [notes, setNotes] = useState<Record<string, string>>({});
  const [failed, setFailed] = useState(false);
  const [accepting, setAccepting] = useState(false);
  const base = tenantId && project ? `/tenants/${tenantId}/projects/${project.id}/plan/relation-proposals` : null;

  const load = useCallback(async () => {
    if (!live || !base) {
      setProposals([]);
      return;
    }
    try {
      const list = await apiFetch<RelationProposal[]>(base);
      setProposals(Array.isArray(list) ? list : []);
      setFailed(false);
    } catch {
      setFailed(true);
    }
  }, [live, base]);

  useEffect(() => {
    void load();
  }, [load]);

  const send = (proposal: RelationProposal, accept: boolean) =>
    run(() =>
      apiFetch(`${base}/${proposal.id}/decide`, {
        method: 'POST',
        body: JSON.stringify({ accept, note: (notes[proposal.id] ?? '').trim() || null }),
      }),
    );

  async function decide(proposal: RelationProposal, accept: boolean) {
    if ((await send(proposal, accept)) === undefined) return;
    await load();
    if (accept) await refresh();
  }

  const open = proposals.filter((proposal) => proposal.status === 'Proposed');
  const isStale = (proposal: RelationProposal) => Boolean(proposal.replaces) && proposal.replaces?.status !== 'Active';
  const acceptable = open.filter((proposal) => !isStale(proposal));

  async function acceptAll() {
    setAccepting(true);
    try {
      // One after the other, and stop at the first that is refused, so its message stays on screen.
      for (const proposal of acceptable) {
        if ((await send(proposal, true)) === undefined) break;
      }
    } finally {
      setAccepting(false);
    }
    await load();
    await refresh();
  }

  if (!live || (open.length === 0 && !failed)) return null;

  const title = (id: string, key: string) => knowledge.find((item) => item.id === id)?.title ?? key;
  const itemLink = (id: string, key: string) => (
    <Link className="font-semibold hover:underline" to={`/knowledge?item=${id}`} title={key}>{title(id, key)}</Link>
  );

  return (
    <section className="panel rounded-2xl p-5" aria-labelledby="relation-proposals-title">
      <p className="text-[11px] font-semibold uppercase tracking-[0.18em] text-amber-700">Awaiting your decision</p>
      <div className="mt-2 flex flex-wrap items-start justify-between gap-3">
        <h2 id="relation-proposals-title" className="font-display text-xl font-bold">Relations proposed by agents ({open.length})</h2>
        {acceptable.length > 1 && project?.mayManage !== false ? (
          <button type="button" className="btn btn-ghost text-xs" disabled={busy || accepting} onClick={acceptAll}>
            Accept all {acceptable.length}
          </button>
        ) : null}
      </div>
      <p className="mt-1 max-w-3xl text-sm text-[var(--muted)]">
        Is each sentence true? Accepting records it in the design with the agent&apos;s reason. Until then nothing has changed.
      </p>
      {failed ? (
        <p role="alert" className="mt-3 text-sm text-rose-800">The proposed relations could not be loaded. Check the API and your project access.</p>
      ) : null}
      <ul className="mt-4 space-y-3">
        {open.map((proposal) => {
          const details = describeDetails(proposal.relationTypeCode, proposal.details, types);
          const before = proposal.replaces ? describeDetails(proposal.replaces.relationTypeCode, proposal.replaces.details, types) : null;
          const stale = isStale(proposal);
          return (
            <li key={proposal.id} className="rounded-lg border border-[var(--line)] bg-white p-3 text-sm">
              <p>
                {itemLink(proposal.sourceItemId, proposal.sourceKey)}{' '}
                <strong className="text-[var(--signal)]">{phrases.get(proposal.relationTypeCode)?.phrase ?? relationWords(proposal.relationTypeCode)}</strong>{' '}
                {itemLink(proposal.targetItemId, proposal.targetKey)}
              </p>
              {details ? <p className="mt-0.5 text-xs text-[var(--ink-soft)]">{details}</p> : null}
              <p className="mt-1 whitespace-pre-wrap text-xs text-[var(--muted)]">Because: {proposal.rationale}</p>
              {proposal.replaces ? (
                <p className="mt-2 rounded bg-amber-50 px-2 py-1 text-xs text-amber-900">
                  {stale
                    ? 'The relation this would change has been removed since, so it can only be rejected.'
                    : `Instead of: ${proposal.replaces.reads}${before ? ` (${before})` : ''}`}
                </p>
              ) : null}
              <label className="mt-3 block text-xs font-semibold">
                Note (optional, the agent reads it)
                <input
                  className="field mt-1 w-full font-normal"
                  value={notes[proposal.id] ?? ''}
                  maxLength={2000}
                  onChange={(event) => setNotes({ ...notes, [proposal.id]: event.target.value })}
                  placeholder="Why you accept or reject it"
                />
              </label>
              <Deciders>
                <div className="mt-3 flex flex-wrap gap-2">
                  <button
                    type="button"
                    className="rounded-lg border border-teal-700 px-3 py-2 text-xs font-semibold text-teal-800 disabled:opacity-50"
                    disabled={busy || accepting || stale}
                    aria-label={`Accept: ${proposal.reads}`}
                    onClick={() => decide(proposal, true)}
                  >
                    Accept
                  </button>
                  <button
                    type="button"
                    className="rounded-lg border border-[var(--line)] px-3 py-2 text-xs font-semibold disabled:opacity-50"
                    disabled={busy || accepting}
                    aria-label={`Reject: ${proposal.reads}`}
                    onClick={() => decide(proposal, false)}
                  >
                    Reject
                  </button>
                </div>
              </Deciders>
            </li>
          );
        })}
      </ul>
    </section>
  );
}
