import { FormEvent, useCallback, useEffect, useState } from 'react';
import { apiFetch } from '../lib/api';
import { decisionWords } from '../lib/history';
import { loadStoppedWork, type StoppedWork } from '../lib/stoppedWork';
import { useActHere } from '../lib/useActHere';
import { whenWords } from '../lib/workStatus';
import { useWorkspace } from '../workspace/WorkspaceContext';
import { EmptyState, Panel } from './Panel';

/** What can happen to stopped work, and what each choice means for it. */
const CHOICES: { kind: string; means: string; unscoped?: boolean }[] = [
  { kind: 'ContinueUnchanged', means: 'What it builds did not change. Agents go on with it on the current plan.' },
  { kind: 'ContinueAfterContextRefresh', means: 'Agents go on with it once they have read the current design again.' },
  { kind: 'Supersede', means: 'It becomes a new piece of work on the current plan. The old one is closed.', unscoped: true },
  { kind: 'Replan', means: 'It waits until the design for it is changed.', unscoped: true },
  { kind: 'Block', means: 'It waits. You can decide otherwise later.', unscoped: true },
  { kind: 'Cancel', means: 'It is closed for good, and no agent takes it any more.', unscoped: true },
];

/** What the last lock did to running work, and the decisions it left to an Owner or Admin. */
export function StoppedWorkPanel({ tenantId, projectId, knowledge, onDone }: {
  tenantId: string;
  projectId: string;
  knowledge: { id: string; key: string }[];
  onDone: () => void;
}) {
  const [stopped, setStopped] = useState<StoppedWork | null>(null);
  const [saved, setSaved] = useState('');
  const base = `/tenants/${tenantId}/projects/${projectId}`;

  const load = useCallback(async () => {
    setStopped(await loadStoppedWork(base).catch(() => null));
  }, [base]);

  useEffect(() => {
    void load();
  }, [load]);

  async function decided(objective: string, kind: string) {
    setSaved(`${decisionWords(kind)}: ${objective}`);
    await load();
    onDone();
  }

  const report = stopped?.report;
  const keyOf = new Map(knowledge.map((item) => [item.id, item.key]));
  // The report also names the work itself. That is listed below by its name, so only items of the design are named here.
  const changed = [...new Set((report?.findings ?? []).flatMap((finding) => keyOf.get(finding.itemId) ?? []))];
  const continued = (stopped?.decisions ?? []).filter((decision) => decision.continuationWorkPackageId).length;
  return (
    <Panel title="What the last lock did to running work" subtitle="Work that still fits goes on by itself. The rest waits here until you say what happens to it.">
      {!report ? (
        <EmptyState label="Nothing was stopped. A lock that changes the design can stop work." />
      ) : (
        <div className="space-y-4 p-5">
          {changed.length > 0 ? <p className="text-sm">Changed, or reached by the change: {changed.join(', ')}.</p> : null}
          {continued > 0 ? (
            <p className="text-sm text-teal-900">
              {continued} {continued === 1 ? 'piece of work goes' : 'pieces of work go'} on with the current plan.
            </p>
          ) : null}
          {saved ? <p role="status" className="rounded-lg bg-teal-50 px-3 py-2 text-sm text-teal-900">Saved. {saved}</p> : null}
          {stopped.packages.length === 0 ? (
            <p className="text-sm text-[var(--muted)]">No stopped work is waiting for a decision.</p>
          ) : (
            <ul className="space-y-3">
              {stopped.packages.map(({ work, decision }) => (
                <li key={work.id} className="rounded-lg border border-[var(--line)] px-4 py-3 text-sm" aria-label={work.objective}>
                  <p className="break-words font-semibold" title={work.key}>{work.objective}</p>
                  {decision ? (
                    <>
                      <p className="mt-1 break-words">
                        <span className="font-semibold">{decisionWords(decision.kind)}.</span> {decision.reason}
                        {decision.authorizedAt ? <span className="text-[var(--muted)]"> Decided {whenWords(decision.authorizedAt)}.</span> : null}
                      </p>
                      <details className="mt-2">
                        <summary className="cursor-pointer text-xs font-semibold text-[var(--signal)]">Decide otherwise</summary>
                        <Decide base={base} reportId={report.id} work={work} onSaved={decided} />
                      </details>
                    </>
                  ) : (
                    <>
                      <p className="mt-1 text-amber-900">It stopped because a newer plan was locked.</p>
                      <Decide base={base} reportId={report.id} work={work} onSaved={decided} />
                    </>
                  )}
                </li>
              ))}
            </ul>
          )}
        </div>
      )}
    </Panel>
  );
}

function Decide({ base, reportId, work, onSaved }: {
  base: string;
  reportId: string;
  work: { id: string; objective: string; unscoped: boolean };
  onSaved: (objective: string, kind: string) => Promise<void>;
}) {
  const { live, project } = useWorkspace();
  const { act, busy, refused } = useActHere();
  const [kind, setKind] = useState('');
  const [reason, setReason] = useState('');
  // Work that does not say what it builds cannot simply go on: nobody can tell whether the change reaches it.
  const choices = CHOICES.filter((choice) => !work.unscoped || choice.unscoped);
  const chosen = choices.find((choice) => choice.kind === kind);

  if (project?.mayManage === false) return <p className="mt-2 text-xs text-[var(--muted)]">An Owner or Admin decides what happens to it.</p>;

  async function submit(event: FormEvent) {
    event.preventDefault();
    if (!chosen || !reason.trim()) return;
    const saved = await act('decide', () => apiFetch(`${base}/impact-reports/${reportId}/rebase-decisions`, {
      method: 'POST',
      body: JSON.stringify({ workPackageId: work.id, kind, reason: reason.trim() }),
    }));
    if (saved !== undefined) await onSaved(work.objective, kind);
  }

  return (
    <form className="mt-3 flex flex-wrap items-end gap-2" onSubmit={submit}>
      <label className="text-xs font-semibold">
        What happens to it
        <select className="field mt-1 w-full font-normal" value={kind} onChange={(event) => setKind(event.target.value)}>
          <option value="">Choose…</option>
          {choices.map((choice) => <option key={choice.kind} value={choice.kind}>{decisionWords(choice.kind)}</option>)}
        </select>
      </label>
      <label className="min-w-0 grow basis-56 text-xs font-semibold">
        Why
        <input className="field mt-1 w-full font-normal" value={reason} maxLength={500} autoComplete="off" onChange={(event) => setReason(event.target.value)} />
      </label>
      <button type="submit" className={`btn ${kind === 'Cancel' ? 'btn-danger' : 'btn-primary'}`} disabled={!live || busy || !chosen || !reason.trim()}>
        {kind === 'Cancel' ? 'Drop it' : 'Save'}
      </button>
      {chosen ? <p className="w-full text-xs text-[var(--muted)]">{chosen.means}</p> : null}
      {refused('decide')}
    </form>
  );
}
