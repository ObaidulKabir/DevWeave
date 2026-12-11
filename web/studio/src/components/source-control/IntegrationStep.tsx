import { FormEvent, useState } from 'react';
import { createPortal } from 'react-dom';
import { apiFetch } from '../../lib/api';
import { INTEGRATION_STAGES, isDecided, nextStage } from '../../lib/sourceControl';
import type { IntegrationQueueItem } from '../../lib/types';
import { useActHere } from '../../lib/useActHere';
import { whenWords } from '../../lib/workStatus';
import { useWorkspace } from '../../workspace/WorkspaceContext';
import { ConfirmDialog } from '../ConfirmDialog';
import { ReasonDialog } from '../ReasonDialog';
import { StateBadge } from '../StateBadge';
import { CommitLink, PullRequestLink } from './CommitLink';

const nameOfItem = ({ changeSet }: IntegrationQueueItem) => changeSet?.packageObjective ?? changeSet?.packageKey ?? 'A commit that is no longer on record';

/** A commit somebody asked to integrate, and what was decided about it. */
export function IntegrationSummary({ item, titled = true }: {
  item: IntegrationQueueItem;
  /** False where the name of the work is already there. */
  titled?: boolean;
}) {
  const changeSet = item.changeSet;
  return (
    <>
      <div className="flex flex-wrap items-start justify-between gap-2">
        <p className="min-w-0 break-words font-semibold">{titled ? nameOfItem(item) : isDecided(item.status) ? 'What was decided' : 'An agent asks to integrate this'}</p>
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
      <OnGitHub item={item} />
    </>
  );
}

/** What GitHub told, next to what people recorded. They are different facts, and it shows when they do not agree. */
function OnGitHub({ item: { status, onGitHub } }: { item: IntegrationQueueItem }) {
  if (!onGitHub) return null;
  const link = <a className="font-semibold text-[var(--signal)] hover:underline" href={onGitHub.url} target="_blank" rel="noreferrer">PR #{onGitHub.number}</a>;
  if (onGitHub.state !== 'Merged') {
    return <p className="mt-1 text-[var(--muted)]">GitHub: {link} is {onGitHub.state === 'Closed' ? 'closed without merging' : 'not merged yet'}.{status === 'Merged' || status === 'Verified' ? ' Somebody recorded here that it was merged.' : ''}</p>;
  }
  const when = whenWords(onGitHub.changedAt);
  return status === 'Accepted'
    ? <p className="mt-1 text-emerald-800">GitHub: {link} was merged, {when}.</p>
    : <p className="mt-1 text-amber-900">GitHub: {link} was merged, {when}, {status === 'Rejected' ? 'although it was rejected here' : 'before anybody accepted it here'}.</p>;
}

/** The decision, and for who wants to keep them the steps before it, unless it is `brief`. DevWeave merges nothing itself. */
export function IntegrationDecision({ item, base, onChanged, brief = false }: { item: IntegrationQueueItem; base: string; onChanged: () => Promise<void>; brief?: boolean }) {
  const { live } = useWorkspace();
  const { act, busy, refused } = useActHere();
  const [asking, setAsking] = useState<'accept' | 'reject' | null>(null);
  /** What the reader picked. Until then it is the step that usually comes next. */
  const [chosen, setChosen] = useState<string | null>(null);
  const [note, setNote] = useState('');
  const next = nextStage(item.status);
  const stage = chosen ?? (next === 'Accept' ? 'Verified' : next);

  async function send(path: string, body: object) {
    const answer = await act('step', () => apiFetch(`${base}/coordination/integration-queue/${item.id}/${path}`, { method: 'POST', body: JSON.stringify(body) }));
    // What was typed stays when it was refused, so that it can be corrected.
    if (answer || path !== 'reject') setAsking(null);
    if (answer) {
      setNote('');
      setChosen(null);
    }
    await onChanged();
  }

  function record(event: FormEvent) {
    event.preventDefault();
    if (note.trim()) void send('stage', { stage, note: note.trim() });
  }

  return (
    <>
      <div className="mt-3 flex flex-wrap gap-2">
        <button type="button" className="btn btn-primary" disabled={!live || busy} onClick={() => setAsking('accept')}>Accept…</button>
        <button type="button" className="btn btn-ghost" disabled={!live || busy} onClick={() => setAsking('reject')}>Reject…</button>
      </div>
      {asking === 'reject' ? null : refused('step')}
      {brief ? null : <details className="mt-3">
        <summary className="cursor-pointer text-xs font-semibold text-[var(--signal)]">Only write down a step</summary>
        <form className="mt-2 flex flex-wrap items-end gap-2" onSubmit={record}>
          <label className="text-xs font-semibold">
            Step
            <select className="field mt-1 w-full font-normal" value={stage} onChange={(event) => setChosen(event.target.value)}>
              {INTEGRATION_STAGES.map((name) => <option key={name} value={name}>{name}</option>)}
            </select>
          </label>
          <label className="min-w-0 grow basis-56 text-xs font-semibold">
            Note
            <input className="field mt-1 w-full font-normal" value={note} maxLength={500} autoComplete="off" placeholder="What you did, or where to find it" onChange={(event) => setNote(event.target.value)} />
          </label>
          <button type="submit" className="btn btn-ghost" disabled={!live || busy || !note.trim()}>Record</button>
        </form>
      </details>}
      {/* A panel blurs what is behind it, which would keep the dialog inside the panel. So it goes on the page itself. */}
      {createPortal(<ConfirmDialog
        open={asking === 'accept'}
        title="Accept this integration?"
        body="DevWeave first checks that the work is still on the current plan. If it is not, DevWeave rejects it and says why. You cannot undo either answer, and nothing changes on GitHub: you merge there."
        confirmLabel="Accept"
        busy={busy}
        onCancel={() => setAsking(null)}
        onConfirm={() => void send('decide', { expectedFence: 0 })}
      />, document.body)}
      <ReasonDialog
        open={asking === 'reject'}
        title="Reject this integration?"
        body="You cannot undo this, and an agent has to ask again. Nothing changes on GitHub."
        placeholder="What has to change"
        confirmLabel="Reject"
        danger
        busy={busy}
        refused={refused('step')}
        onCancel={() => setAsking(null)}
        onConfirm={(reason) => void send('reject', { reason })}
      />
    </>
  );
}
