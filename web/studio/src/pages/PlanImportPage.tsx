import { useCallback, useEffect, useMemo, useState } from 'react';
import { Link } from 'react-router-dom';
import { AgentPushCallout } from '../components/AgentPushCallout';
import { EmptyState, Panel } from '../components/Panel';
import { PlanBreakdownView } from '../components/PlanBreakdownView';
import { StateBadge } from '../components/StateBadge';
import { apiFetch } from '../lib/api';
import { channelMessageCount } from '../lib/coordination';
import { formatWhen, shortId } from '../lib/format';
import { countCreated, countSelection, describeCounts, toggleKnowledge, toggleWork } from '../lib/planSelection';
import { PLAN_IMPORTS_CHANGED } from '../lib/usePendingPlanImports';
import type { PlanBreakdown } from '../lib/types';
import { useWorkspace } from '../workspace/WorkspaceContext';

type PlanImportSummary = {
  id: string;
  idempotencyKey: string;
  payloadHash: string;
  requireEmptyProject: boolean;
  status: string;
  proposedBy: string;
  proposedAt: string;
  reviewedBy?: string | null;
  reviewedAt?: string | null;
  decisionNote?: string | null;
  knowledgeCount: number;
  outlineCount: number;
  relationCount: number;
  milestoneCount: number;
  workItemCount: number;
  codebaseTargetCount?: number;
};

type PlanImportDetail = PlanImportSummary & {
  payload: {
    idempotencyKey: string;
    requireEmptyProject: boolean;
    knowledge: Array<{
      ref: string;
      key: string;
      title: string;
      typeId: string;
      schemaVersion: string;
      classification: string;
      representationKind: string;
      content: string;
      reason: string;
      description?: string | null;
    }>;
    outline: Array<{ itemRef: string; parentRef?: string | null; position: number }>;
    relations: Array<{ sourceRef: string; targetRef: string; relationTypeCode: string }>;
    milestones: Array<{ ref: string; key: string; title: string }>;
    workItems: Array<{
      ref: string;
      key: string;
      title: string;
      description: string;
      priority: string;
      milestoneRef?: string | null;
      dependsOnRefs?: string[] | null;
    }>;
    workLinks?: Array<{ workItemRef: string; knowledgeRef: string }> | null;
    codebaseTargets?: Array<{
      ref: string;
      provider: string;
      repositoryId: string;
      targetBranch: string;
      baseCommitSha: string;
      reason?: string | null;
    }> | null;
  };
  resultMapping?: Record<string, string> | null;
  /** Refs such as knowledge:adr or work:w2 that an approved proposal did not create. */
  declinedRefs?: string[] | null;
  /** How the proposal breaks requirements into interdependent work. */
  breakdown?: PlanBreakdown | null;
};

/** Human label for a declined ref such as knowledge:adr, work:w2 or codebase:repo. */
function declinedLabel(detail: PlanImportDetail, key: string): string {
  const [kind, ...rest] = key.split(':');
  const ref = rest.join(':');
  if (kind === 'knowledge') {
    const item = detail.payload.knowledge.find((k) => k.ref === ref);
    return item ? `Knowledge: ${item.title} (${item.key})` : key;
  }
  if (kind === 'work') {
    const item = detail.payload.workItems.find((w) => w.ref === ref);
    return item ? `Work item: ${item.title} (${item.key})` : key;
  }
  if (kind === 'codebase') {
    const target = (detail.payload.codebaseTargets ?? []).find((t) => t.ref === ref);
    return target ? `Git pointer: ${target.provider}:${target.repositoryId}` : key;
  }
  return key;
}

export function PlanImportPage() {
  const { tenantId, project, live, busy, run, refresh, channels } = useWorkspace();
  const postedMessages = useMemo(() => channelMessageCount(channels), [channels]);
  const [rows, setRows] = useState<PlanImportSummary[]>([]);
  const [selectedId, setSelectedId] = useState<string>('');
  const [detail, setDetail] = useState<PlanImportDetail | null>(null);
  const [note, setNote] = useState('');
  const [message, setMessage] = useState('');
  // Items the owner has ticked for approval. Everything starts ticked; unticked items are declined.
  const [selK, setSelK] = useState<Set<string>>(new Set());
  const [selW, setSelW] = useState<Set<string>>(new Set());
  const [selT, setSelT] = useState<Set<string>>(new Set());

  const base = tenantId && project ? `/tenants/${tenantId}/projects/${project.id}/plan-import-proposals` : null;

  const load = useCallback(async () => {
    if (!base || !live) {
      setRows([]);
      setDetail(null);
      return;
    }
    const list = await apiFetch<PlanImportSummary[]>(`${base}/`);
    const next = Array.isArray(list) ? list : [];
    setRows(next);
    setSelectedId((current) => {
      if (current && next.some((row) => row.id === current)) return current;
      return next[0]?.id ?? '';
    });
  }, [base, live]);

  useEffect(() => {
    if (!live) return;
    void run(() => load());
  }, [live, run, load]);

  useEffect(() => {
    if (!base || !live || !selectedId) {
      setDetail(null);
      return;
    }
    void run(async () => {
      const next = await apiFetch<PlanImportDetail>(`${base}/${selectedId}`);
      setDetail(next);
    });
  }, [base, live, selectedId, run]);

  useEffect(() => {
    if (!detail) return;
    setSelK(new Set(detail.payload.knowledge.map((k) => k.ref)));
    setSelW(new Set(detail.payload.workItems.map((w) => w.ref)));
    setSelT(new Set((detail.payload.codebaseTargets ?? []).map((t) => t.ref)));
    // Reset only when a different proposal is opened or its status changes, not on every refresh.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [detail?.id, detail?.status]);

  const everythingSelected = detail
    ? selK.size === detail.payload.knowledge.length &&
      selW.size === detail.payload.workItems.length &&
      selT.size === (detail.payload.codebaseTargets ?? []).length
    : true;
  const selectedCounts = detail ? countSelection(detail.payload, selK, selW, selT) : null;
  const createdCounts = detail
    ? countCreated(detail.payload, detail.resultMapping)
    : { knowledge: 0, outline: 0, relations: 0, milestones: 0, workItems: 0, codebaseTargets: 0 };

  async function decide(action: 'approve' | 'reject') {
    if (!base || !selectedId) return;
    setMessage('');
    const partial = action === 'approve' && !everythingSelected;
    await run(async () => {
      const updated = await apiFetch<PlanImportDetail>(`${base}/${selectedId}/${action}`, {
        method: 'POST',
        body: JSON.stringify({
          note: note.trim() || null,
          // Omitted for a full approval so the whole bundle is applied exactly as before.
          ...(partial
            ? { knowledgeRefs: [...selK], workItemRefs: [...selW], codebaseTargetRefs: [...selT] }
            : {}),
        }),
      });
      setDetail(updated);
      setNote('');
      setMessage(
        action === 'reject'
          ? 'Plan proposal rejected.'
          : partial
            ? `Plan proposal approved in part: ${(updated.declinedRefs ?? []).length} item(s) declined.`
            : 'Plan proposal approved and materialized.',
      );
      await load();
      await refresh();
      window.dispatchEvent(new Event(PLAN_IMPORTS_CHANGED));
    });
  }

  return (
    <div className="space-y-6">
      <section className="panel rounded-2xl px-6 py-6">
        <p className="text-[11px] font-semibold uppercase tracking-[0.18em] text-[var(--signal)]">Control plane · Review</p>
        <h2 className="font-display mt-2 text-3xl font-bold tracking-tight">Plan review</h2>
        <p className="mt-2 max-w-3xl text-sm leading-relaxed text-[var(--muted)]">
          Desktop planning agents submit full plan bundles via <code className="font-mono text-xs">propose_initial_plan</code>.
          Review the immutable payload here; approve to materialize Knowledge, Relations, outline, and Work without retyping.
          See also <Link className="font-semibold text-[var(--signal)] hover:underline" to="/plan-outline">Plan outline</Link>.
        </p>
        {message ? <p className="mt-4 text-sm text-[var(--ink)]">{message}</p> : null}
      </section>
      <AgentPushCallout
        pendingPlanImports={rows.filter((row) => row.status === 'Proposed').length}
        channelMessageCount={postedMessages}
      />

      <div className="grid gap-6 xl:grid-cols-[20rem_minmax(0,1fr)]">
        <Panel title="Proposals" subtitle={project ? project.name : 'Select an application'}>
          {!live ? (
            <EmptyState label="Sign in with Live API to review plan imports." />
          ) : rows.length === 0 ? (
            <EmptyState
              label={
                postedMessages > 0
                  ? 'No propose_initial_plan proposals. Agent send_project_message payloads are on Coordination.'
                  : 'No plan import proposals yet.'
              }
            />
          ) : (
            <ul className="divide-y divide-[var(--line)]">
              {rows.map((row) => (
                <li key={row.id}>
                  <button
                    type="button"
                    className={`flex w-full flex-col gap-1 px-4 py-3 text-left transition ${
                      selectedId === row.id ? 'bg-teal-50' : 'hover:bg-[var(--mist)]'
                    }`}
                    onClick={() => setSelectedId(row.id)}
                  >
                    <div className="flex items-center justify-between gap-2">
                      <span className="font-mono text-xs">{shortId(row.id)}</span>
                      <StateBadge value={row.status} />
                    </div>
                    <span className="text-sm font-semibold text-[var(--ink)]">{row.idempotencyKey}</span>
                    <span className="text-[11px] text-[var(--muted)]">
                      {row.knowledgeCount} knowledge · {row.workItemCount} work
                      {(row.codebaseTargetCount ?? 0) > 0 ? ` · ${row.codebaseTargetCount} git` : ''} · {formatWhen(row.proposedAt)}
                    </span>
                  </button>
                </li>
              ))}
            </ul>
          )}
        </Panel>

        <Panel
          title="Payload review"
          subtitle={detail ? `hash ${detail.payloadHash.slice(0, 12)}…` : 'Select a proposal'}
        >
          {!detail ? (
            <EmptyState label="Choose a proposal to inspect its immutable contents." />
          ) : (
            <div className="space-y-5 px-5 py-5">
              <dl className="grid gap-3 sm:grid-cols-2 text-sm">
                <div>
                  <dt className="text-[11px] uppercase tracking-[0.12em] text-[var(--muted)]">Status</dt>
                  <dd className="mt-1"><StateBadge value={detail.status} /></dd>
                </div>
                <div>
                  <dt className="text-[11px] uppercase tracking-[0.12em] text-[var(--muted)]">Empty-project required</dt>
                  <dd className="mt-1">{detail.requireEmptyProject ? 'Yes' : 'No'}</dd>
                </div>
                <div>
                  <dt className="text-[11px] uppercase tracking-[0.12em] text-[var(--muted)]">Proposed by</dt>
                  <dd className="mt-1 font-mono text-xs">{detail.proposedBy}</dd>
                </div>
                <div>
                  <dt className="text-[11px] uppercase tracking-[0.12em] text-[var(--muted)]">Proposed at</dt>
                  <dd className="mt-1">{formatWhen(detail.proposedAt)}</dd>
                </div>
              </dl>

              {detail.status === 'Proposed' ? (
                <div className="flex flex-wrap items-center gap-2 rounded-xl border border-[var(--line)] bg-[var(--mist)]/40 px-4 py-3 text-sm">
                  <p className="min-w-0 flex-1 text-[var(--ink-soft)]">
                    Tick what you want to approve. Anything unticked is declined when you decide.
                  </p>
                  <button
                    type="button"
                    className="btn btn-ghost px-2 py-1 text-xs"
                    disabled={busy}
                    onClick={() => {
                      setSelK(new Set(detail.payload.knowledge.map((k) => k.ref)));
                      setSelW(new Set(detail.payload.workItems.map((w) => w.ref)));
                      setSelT(new Set((detail.payload.codebaseTargets ?? []).map((t) => t.ref)));
                    }}
                  >
                    Select all
                  </button>
                  <button
                    type="button"
                    className="btn btn-ghost px-2 py-1 text-xs"
                    disabled={busy}
                    onClick={() => {
                      setSelK(new Set());
                      setSelW(new Set());
                      setSelT(new Set());
                    }}
                  >
                    Select none
                  </button>
                </div>
              ) : null}

              <section>
                <h3 className="font-display text-lg font-bold">Knowledge</h3>
                <ul className="mt-3 space-y-3">
                  {detail.payload.knowledge.map((item) => (
                    <li
                      key={item.ref}
                      className={`rounded-xl border border-[var(--line)] bg-white px-4 py-3 ${
                        detail.status === 'Proposed' && !selK.has(item.ref) ? 'opacity-60' : ''
                      }`}
                    >
                      <div className="flex items-start gap-3">
                        {detail.status === 'Proposed' ? (
                          <input
                            type="checkbox"
                            className="mt-1"
                            aria-label={`Approve ${item.title}`}
                            checked={selK.has(item.ref)}
                            disabled={busy}
                            onChange={(event) =>
                              setSelK(toggleKnowledge(detail.payload, selK, item.ref, event.target.checked))
                            }
                          />
                        ) : null}
                        <div className="min-w-0 flex-1">
                          <p className="text-sm font-semibold">
                            {item.title} <span className="font-mono text-[11px] text-[var(--muted)]">({item.key})</span>
                          </p>
                          <p className="mt-1 text-[11px] text-[var(--muted)]">
                            {item.typeId}@{item.schemaVersion} · {item.classification} · {item.representationKind}
                          </p>
                          <pre className="mt-2 max-h-40 overflow-auto rounded-lg bg-[var(--mist)]/50 px-3 py-2 font-mono text-[11px] whitespace-pre-wrap">
                            {item.content}
                          </pre>
                        </div>
                      </div>
                    </li>
                  ))}
                </ul>
              </section>

              <section>
                <h3 className="font-display text-lg font-bold">Outline</h3>
                <ul className="mt-2 space-y-1 font-mono text-xs text-[var(--muted)]">
                  {detail.payload.outline.map((node) => (
                    <li key={node.itemRef}>
                      {node.parentRef ? `${node.parentRef} → ` : 'root → '}
                      {node.itemRef} (pos {node.position})
                    </li>
                  ))}
                </ul>
              </section>

              <section>
                <h3 className="font-display text-lg font-bold">Relations / Work</h3>
                <p className="mt-1 text-sm text-[var(--muted)]">
                  {detail.payload.relations.length} relations · {detail.payload.milestones.length} milestones ·{' '}
                  {detail.payload.workItems.length} work items · {(detail.payload.workLinks ?? []).length} work links
                  · {(detail.payload.codebaseTargets ?? []).length} git pointers
                </p>
                {(detail.payload.codebaseTargets ?? []).length > 0 ? (
                  <ul className="mt-2 space-y-1 font-mono text-xs text-[var(--muted)]">
                    {(detail.payload.codebaseTargets ?? []).map((target) => (
                      <li key={target.ref} className="flex items-center gap-2">
                        {detail.status === 'Proposed' ? (
                          <input
                            type="checkbox"
                            aria-label={`Approve git pointer ${target.repositoryId}`}
                            checked={selT.has(target.ref)}
                            disabled={busy}
                            onChange={(event) => {
                              const next = new Set(selT);
                              if (event.target.checked) next.add(target.ref);
                              else next.delete(target.ref);
                              setSelT(next);
                            }}
                          />
                        ) : null}
                        <span>
                          {target.provider}:{target.repositoryId} @ {target.targetBranch} #{target.baseCommitSha.slice(0, 12)}
                        </span>
                      </li>
                    ))}
                  </ul>
                ) : null}
                <ul className="mt-2 space-y-1 text-sm">
                  {detail.payload.workItems.map((item) => (
                    <li
                      key={item.ref}
                      className={`flex items-center gap-2 ${
                        detail.status === 'Proposed' && !selW.has(item.ref) ? 'opacity-60' : ''
                      }`}
                    >
                      {detail.status === 'Proposed' ? (
                        <input
                          type="checkbox"
                          aria-label={`Approve work item ${item.title}`}
                          checked={selW.has(item.ref)}
                          disabled={busy}
                          onChange={(event) =>
                            setSelW(toggleWork(detail.payload, selW, item.ref, event.target.checked))
                          }
                        />
                      ) : null}
                      <span>
                        <span className="font-semibold">{item.title}</span>{' '}
                        <span className="font-mono text-[11px] text-[var(--muted)]">{item.key}</span>
                        {(item.dependsOnRefs ?? []).length > 0 ? (
                          <span className="ml-2 text-[11px] text-[var(--muted)]">
                            needs {(item.dependsOnRefs ?? []).join(', ')}
                          </span>
                        ) : null}
                      </span>
                    </li>
                  ))}
                </ul>
              </section>

              {detail.breakdown ? (
                <PlanBreakdownView
                  breakdown={detail.breakdown}
                  work={detail.payload.workItems}
                  knowledge={detail.payload.knowledge}
                  included={detail.status === 'Proposed' ? selW : undefined}
                />
              ) : null}

              {detail.status !== 'Proposed' ? (
                <p className="rounded-xl border border-[var(--line)] bg-[var(--mist)]/40 px-4 py-3 text-sm" data-testid="decision-note">
                  <span className="font-semibold">{detail.status}</span>
                  {detail.reviewedAt ? ` ${formatWhen(detail.reviewedAt)}` : ''}.{' '}
                  {detail.decisionNote ? <>Reason: {detail.decisionNote}</> : 'No reason was recorded.'}
                </p>
              ) : null}

              {detail.status === 'Proposed' ? (
                <div className="space-y-3 border-t border-[var(--line)] pt-4">
                  <label className="block space-y-1">
                    <span className="text-[11px] font-semibold uppercase tracking-[0.12em] text-[var(--muted)]">
                      Decision note (optional)
                    </span>
                    <textarea
                      className="field min-h-[4rem]"
                      value={note}
                      disabled={busy}
                      onChange={(event) => setNote(event.target.value)}
                    />
                  </label>
                  <p className="text-sm text-[var(--ink-soft)]" data-testid="approve-summary">
                    Approving creates {selectedCounts ? describeCounts(selectedCounts) : 'nothing'}
                    {everythingSelected ? '' : '; the unticked items are declined'}. Rejecting creates nothing.
                  </p>
                  {selK.size === 0 ? (
                    <p className="text-xs text-amber-800">Tick at least one knowledge item to approve, or reject the proposal.</p>
                  ) : null}
                  <div className="flex flex-wrap gap-2">
                    <button
                      type="button"
                      className="btn btn-primary"
                      disabled={busy || selK.size === 0}
                      onClick={() => void decide('approve')}
                    >
                      {everythingSelected ? 'Approve and materialize' : 'Approve selected'}
                    </button>
                    <button type="button" className="btn btn-ghost" disabled={busy} onClick={() => void decide('reject')}>
                      Reject
                    </button>
                  </div>
                </div>
              ) : detail.status === 'Approved' ? (
                <section className="space-y-3 rounded-xl border border-emerald-200 bg-emerald-50 px-4 py-4" role="status">
                  <h3 className="font-display text-lg font-bold text-emerald-900">
                    Approved: {describeCounts(createdCounts)} created
                  </h3>
                  {(detail.declinedRefs ?? []).length > 0 ? (
                    <div className="text-sm text-emerald-950">
                      <p className="font-semibold">Declined and not created:</p>
                      <ul className="mt-1 list-disc pl-5">
                        {(detail.declinedRefs ?? []).map((key) => (
                          <li key={key}>{declinedLabel(detail, key)}</li>
                        ))}
                      </ul>
                    </div>
                  ) : null}
                  <p className="text-sm text-emerald-950">Open the result:</p>
                  <div className="flex flex-wrap gap-2">
                    <Link className="btn btn-primary" to="/plan-outline">View plan outline</Link>
                    {createdCounts.workItems > 0 ? (
                      <Link className="btn btn-ghost" to="/work">View work items</Link>
                    ) : null}
                    <Link className="btn btn-ghost" to="/knowledge">View knowledge</Link>
                    {createdCounts.relations > 0 ? (
                      <Link className="btn btn-ghost" to="/relations">View relations</Link>
                    ) : null}
                  </div>
                  {detail.resultMapping ? (
                    <details>
                      <summary className="cursor-pointer text-xs font-semibold text-emerald-900">Result mapping (proposal ref to created id)</summary>
                      <pre className="mt-2 overflow-auto rounded-xl border border-[var(--line)] bg-white px-3 py-3 font-mono text-[11px]">
                        {JSON.stringify(detail.resultMapping, null, 2)}
                      </pre>
                    </details>
                  ) : null}
                </section>
              ) : detail.resultMapping ? (
                <section>
                  <h3 className="font-display text-lg font-bold">Result mapping</h3>
                  <pre className="mt-2 overflow-auto rounded-xl border border-[var(--line)] bg-white px-3 py-3 font-mono text-[11px]">
                    {JSON.stringify(detail.resultMapping, null, 2)}
                  </pre>
                </section>
              ) : null}
            </div>
          )}
        </Panel>
      </div>
    </div>
  );
}
