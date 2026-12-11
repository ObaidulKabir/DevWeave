import { Deciders } from '../Deciders';
import { FormEvent, useState } from 'react';
import { createPortal } from 'react-dom';
import { apiFetch } from '../../lib/api';
import { INTEGRATION_STAGES, isDecided, nextStage } from '../../lib/sourceControl';
import type { IntegrationQueueItem } from '../../lib/types';
import { useActHere } from '../../lib/useActHere';
import { whenWords } from '../../lib/workStatus';
import { useWorkspace } from '../../workspace/WorkspaceContext';
import { ConfirmDialog } from '../ConfirmDialog';
import { EmptyState, Panel } from '../Panel';
import { StateBadge } from '../StateBadge';
import { CommitLink, PullRequestLink } from './CommitLink';

/** Agents ask for work to be integrated. People record what they did with it, and decide. */
export function IntegrationSection({ queue, base, onChanged }: {
  /** Null when it could not be read. */
  queue: IntegrationQueueItem[] | null;
  base: string;
  onChanged: () => Promise<void>;
}) {
  const waiting = (queue ?? []).filter((item) => !isDecided(item.status));
  const decided = (queue ?? []).filter((item) => isDecided(item.status));
  return (
    <Panel title="Integration" subtitle="Agents ask for a commit to be integrated. You review, test and merge it on GitHub, and record that here. DevWeave merges nothing itself.">
      {queue === null ? (
        <p className="px-5 py-5 text-sm text-[var(--danger)]" role="alert">The requests could not be read. Reload the page to try again.</p>
      ) : queue.length === 0 ? (
        <EmptyState label="No agent has asked to integrate anything yet." />
      ) : (
        <>
          {waiting.length === 0 ? <p className="px-5 py-5 text-sm text-[var(--muted)]">Nothing is waiting for you.</p> : (
            <ul className="divide-y divide-[var(--line)]">
              {waiting.map((item) => (
                <li key={item.id} className="px-5 py-4 text-sm" aria-label={nameOfItem(item)}>
                  <Summary item={item} />
                  <Deciders instead="An Owner or Admin records the next step.">
                    <Decide item={item} base={base} onChanged={onChanged} />
                  </Deciders>
                </li>
              ))}
            </ul>
          )}
          {decided.length > 0 ? (
            <details className="border-t border-[var(--line)] px-5 py-4 text-sm">
              <summary className="cursor-pointer font-semibold">{decided.length} decided</summary>
              <ul className="mt-3 space-y-4">{decided.map((item) => <li key={item.id}><Summary item={item} /></li>)}</ul>
            </details>
          ) : null}
        </>
      )}
    </Panel>
  );
}

const nameOfItem = ({ changeSet }: IntegrationQueueItem) => changeSet?.packageObjective ?? changeSet?.packageKey ?? 'A commit that is no longer on record';

function Summary({ item }: { item: IntegrationQueueItem }) {
  const changeSet = item.changeSet;
  return (
    <>
      <div className="flex flex-wrap items-start justify-between gap-2">
        <p className="min-w-0 break-words font-semibold">{nameOfItem(item)}</p>
        <StateBadge value={item.status} />
      </div>
      <p className="mt-1 break-words text-[var(--muted)]">
        {changeSet ? (
          <>
            Commit <CommitLink sha={changeSet.commitSha} href={changeSet.commitUrl} />
            {changeSet.repositoryId ? ` in ${changeSet.repositoryId}` : ''}
            {changeSet.pullRequestUrl ? <>, <PullRequestLink href={changeSet.pullRequestUrl} /></> : null}.{' '}
          </>
        ) : null}
        Asked {whenWords(item.createdAt)}{item.decidedAt ? `, decided ${whenWords(item.decidedAt)}` : ''}.
      </p>
      {item.outcome ? <p className="mt-1 break-words">{item.outcome}</p> : null}
    </>
  );
}

function Decide({ item, base, onChanged }: { item: IntegrationQueueItem; base: string; onChanged: () => Promise<void> }) {
  const { live } = useWorkspace();
  const { act, busy, refused } = useActHere();
  /** What the reader picked. Until then it is the step that usually comes next. */
  const [chosen, setChosen] = useState<string | null>(null);
  const [note, setNote] = useState('');
  const [asking, setAsking] = useState(false);
  const step = chosen ?? nextStage(item.status);
  const accepting = step === 'Accept';
  const rejecting = step === 'Reject';
  const ready = accepting || note.trim() !== '';

  async function record() {
    const [path, body] = accepting ? ['decide', { expectedFence: 0 }] : rejecting ? ['reject', { reason: note.trim() }] : ['stage', { stage: step, note: note.trim() }];
    const answer = await act('step', () => apiFetch(`${base}/coordination/integration-queue/${item.id}/${path}`, { method: 'POST', body: JSON.stringify(body) }));
    setAsking(false);
    // What was typed stays when it was refused, so that it can be corrected.
    if (answer) {
      setNote('');
      setChosen(null);
    }
    await onChanged();
  }

  function submit(event: FormEvent) {
    event.preventDefault();
    if (!ready) return;
    if (accepting || rejecting) setAsking(true);
    else void record();
  }

  return (
    <>
      <form className="mt-3 flex flex-wrap items-end gap-2" onSubmit={submit}>
        <label className="text-xs font-semibold">
          Next step
          <select className="field mt-1 w-full font-normal" value={step} onChange={(event) => setChosen(event.target.value)}>
            {INTEGRATION_STAGES.map((stage) => <option key={stage} value={stage}>{stage}</option>)}
            <option value="Accept">Accept</option>
            <option value="Reject">Reject</option>
          </select>
        </label>
        {accepting ? null : (
          <label className="min-w-0 grow basis-56 text-xs font-semibold">
            {rejecting ? 'Why' : 'Note'}
            <input className="field mt-1 w-full font-normal" value={note} maxLength={500} autoComplete="off" placeholder={rejecting ? 'What has to change' : 'What you did, or where to find it'} onChange={(event) => setNote(event.target.value)} />
          </label>
        )}
        <button type="submit" className="btn btn-primary" disabled={!live || busy || !ready}>{accepting ? 'Accept…' : rejecting ? 'Reject…' : 'Record'}</button>
      </form>
      {refused('step')}
      {/* A panel blurs what is behind it, which would keep the dialog inside the panel. So it goes on the page itself. */}
      {createPortal(<ConfirmDialog
        open={asking}
        title={rejecting ? 'Reject this integration?' : 'Accept this integration?'}
        body={rejecting
          ? 'You cannot undo this, and an agent has to ask again. Nothing changes on GitHub.'
          : 'DevWeave first checks that the work is still on the current plan. If it is not, DevWeave rejects it and says why. You cannot undo either answer, and nothing changes on GitHub.'}
        confirmLabel={rejecting ? 'Reject' : 'Accept'}
        danger={rejecting}
        busy={busy}
        onCancel={() => setAsking(false)}
        onConfirm={() => void record()}
      />, document.body)}
    </>
  );
}
