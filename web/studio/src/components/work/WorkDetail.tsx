import { Deciders } from '../Deciders';
import { useCallback, useEffect, useMemo, useState, type ReactNode } from 'react';
import { Link } from 'react-router-dom';
import { apiFetch } from '../../lib/api';
import { useTemplates } from '../../lib/catalogue';
import { formatWhen } from '../../lib/format';
import type { KnowledgeItem, KnowledgeRevision, WorkItem } from '../../lib/types';
import { describeGitHub, pullRequestInShort, whereToName, workMark } from '../../lib/pullRequests';
import { criteriaOf, gistOf } from '../../lib/workBasis';
import { waitingFor, workHistory, workSteps, type WorkEvent, type WorkStatus, type WorkTransition } from '../../lib/workStatus';
import { useWorkspace } from '../../workspace/WorkspaceContext';
import { AgentBundle } from '../AgentBundle';
import { WorkProof } from './WorkProof';
import { KnowledgeKindMark } from '../KnowledgeKindMark';

const TONE: Record<WorkStatus['tone'], string> = {
  attention: 'border-amber-300 bg-amber-50 text-amber-950',
  active: 'border-sky-200 bg-sky-50 text-sky-950',
  calm: 'border-[var(--line)] bg-[var(--paper)] text-[var(--ink)]',
  good: 'border-emerald-200 bg-emerald-50 text-emerald-950',
};

/** Everything a person needs to understand one piece of work, and the one thing they can do about it now. */
export function WorkDetail({
  item,
  status,
  nameOf,
  onOpen,
  gitHubConnected,
  gitHubReadsTitles = false,
}: {
  item: WorkItem;
  status: WorkStatus;
  nameOf: (id?: string | null) => string;
  onOpen: (id: string) => void;
  /** Null while that is not known. */
  gitHubConnected: boolean | null;
  /** Whether a pull request title may name work, besides its branch name. */
  gitHubReadsTitles?: boolean;
}) {
  const { tenantId, project, live, run, knowledge, milestones, outline, workItems, refresh } = useWorkspace();
  const base = `/tenants/${tenantId}/projects/${project?.id}/work-items/${item.id}`;
  const [changes, setChanges] = useState<WorkTransition[] | null>(null);

  useEffect(() => {
    if (!live || !tenantId || !project?.id) return;
    let cancelled = false;
    apiFetch<WorkTransition[]>(`${base}/transitions`)
      .then((list) => {
        if (!cancelled) setChanges(Array.isArray(list) ? list : []);
      })
      .catch(() => {
        if (!cancelled) setChanges([]);
      });
    return () => {
      cancelled = true;
    };
    // Every change raises the version, so the history is read again after an action.
  }, [live, tenantId, project?.id, base, item.version]);
  const history: WorkEvent[] | null = useMemo(() => (changes ? workHistory(changes, nameOf) : null), [changes, nameOf]);

  const act = useCallback(
    async (action: string, body: Record<string, unknown>, method = 'POST') => {
      // It may move to another group, and the reader should see where this one went.
      onOpen(item.id);
      const done = await run(() => apiFetch(`${base}/${action}`, { method, body: JSON.stringify({ ...body, expectedVersion: item.version ?? 1 }) }));
      // Also after a refusal: it usually means somebody else was faster, and then the page is out of date.
      await refresh();
      return done !== undefined;
    },
    [base, item.id, item.version, run, refresh, onOpen],
  );

  // For somebody who may do both, checking and approving are one decision. Both are recorded.
  const finish = useCallback(
    async (reason: string) => {
      onOpen(item.id);
      const send = (action: string, expectedVersion: number) =>
        apiFetch<{ item: WorkItem }>(`${base}/${action}`, { method: 'POST', body: JSON.stringify({ reason, expectedVersion }) });
      const done = await run(async () => {
        const checked = await send('verify', item.version ?? 1);
        return send('approve', checked.item.version ?? 1);
      });
      await refresh();
      return done !== undefined;
    },
    [base, item.id, item.version, run, refresh, onOpen],
  );

  const pullRequests = item.pullRequests ?? [];
  const gitHub = describeGitHub(pullRequests);
  const nameIn = whereToName(item.key, gitHubReadsTitles);
  const finished = item.reportedState === 'Completed' && item.plannedState !== 'Cancelled';
  const links = outline.links.filter((link) => link.workItemId === item.id);
  const milestone = milestones.find((entry) => entry.id === item.milestoneId);
  const waits = waitingFor(item, workItems);
  const met = (item.dependsOn ?? []).map((id) => workItems.find((other) => other.id === id)).filter((other): other is WorkItem => Boolean(other) && !waits.includes(other!));
  const neededBy = workItems.filter((other) => other.dependsOn?.includes(item.id));
  const other = (work: WorkItem, note: string) => (
    <li key={work.id}>
      <button type="button" className="text-left font-semibold text-[var(--signal)] hover:underline" onClick={() => onOpen(work.id)}>{work.title}</button>{' '}
      <span className="text-xs text-[var(--muted)]">{note}</span>
    </li>
  );

  return (
    <article className="panel rounded-2xl p-5" aria-labelledby="work-title">
      <p className="text-xs text-[var(--muted)]">
        <span className="font-mono">{item.key}</span>
        {milestone ? <> · part of {milestone.title}</> : null}
        {item.priority === 'High' || item.priority === 'Critical' ? <> · <strong className="text-amber-800">{item.priority.toLowerCase()} priority</strong></> : null}
      </p>
      <h3 id="work-title" className="font-display mt-1 text-xl font-bold">{item.title}</h3>

      <section className={`mt-4 rounded-xl border px-4 py-3 ${TONE[status.tone]}`} aria-labelledby="work-status">
        <h4 id="work-status" className="text-sm font-semibold">{status.short}</h4>
        <p className="mt-1 text-sm leading-relaxed">{status.explain}</p>
        {gitHub && status.group !== 'cancelled' ? (
          <p className="mt-1 text-sm leading-relaxed">
            {gitHub.tone === 'attention' ? <strong>{gitHub.explain}</strong> : gitHub.explain}
          </p>
        ) : null}
        <Deciders instead={null}>
          <NextStep item={item} status={status} act={act} finish={project?.soloApproval ? finish : null} />
        </Deciders>
        {status.needsSecondPerson ? (
          <p className="mt-2 text-sm">
            Do you work alone? An Owner can{' '}
            <Link className="font-semibold underline" to="/settings#approval">let one person do both</Link>.
          </p>
        ) : null}
      </section>

      <ol className="mt-4 grid grid-cols-3 gap-2" aria-label="How far it is">
        {workSteps(item, nameOf).map((step, index) => (
          <li key={step.label} className={`rounded-lg border px-3 py-2 text-xs ${step.done ? 'border-emerald-200 bg-emerald-50' : 'border-[var(--line)] bg-white'}`}>
            <span className="block text-sm font-semibold">
              <span aria-hidden="true">{step.done ? '✓' : index + 1}</span> {step.label}
            </span>
            <span className="text-[var(--muted)]">{step.done ? `by ${step.by ?? 'someone'}` : 'not yet'}</span>
          </li>
        ))}
      </ol>

      <Part title="What it delivers">
        {links.length === 0 ? (
          <p className="text-sm text-[var(--muted)]">Not linked to a design item, so only the description says what it is for.</p>
        ) : (
          <ul className="space-y-3">
            {links.map((link) => {
              const basis = knowledge.find((entry) => entry.id === link.knowledgeItemId);
              return basis ? <Basis key={link.id} basis={basis} revisionId={link.revisionId} /> : null;
            })}
          </ul>
        )}
      </Part>

      <WorkProof key={`proof-${item.id}`} workItemId={item.id} pinned={links.flatMap((link) => {
        const basis = knowledge.find((entry) => entry.id === link.knowledgeItemId);
        return basis ? [{ basis, revisionId: link.revisionId }] : [];
      })} />

      {pullRequests.length > 0 || gitHubConnected || (gitHubConnected === false && finished) ? (
        <Part title="On GitHub">
          {pullRequests.length > 0 ? (
            <ul className="flex flex-wrap gap-2">
              {pullRequests.map((entry) => (
                <li key={entry.url}>
                  <Link className={`inline-block rounded-full border px-3 py-1 text-sm font-semibold hover:underline ${entry.tests === 'Failed' ? 'border-amber-300 bg-amber-50 text-amber-950' : 'border-[var(--line)] bg-white text-[var(--ink-soft)]'}`} to={`/source-control#item-${item.id}`}>
                    {pullRequestInShort(entry)}
                  </Link>
                </li>
              ))}
            </ul>
          ) : gitHubConnected ? (
            <p className="text-sm leading-relaxed text-[var(--muted)]">
              {nameIn ? (
                <>No pull request yet. It shows up here when {nameIn} contains <span className="font-mono">{workMark(item.key)}</span>.</>
              ) : (
                <>
                  No pull request can show up here. Only a title can name a key that is only letters, and this project does not let DevWeave read titles.{' '}
                  <Link className="font-semibold text-[var(--signal)] hover:underline" to="/source-control#github">Change that on Source control</Link>.
                </>
              )}
            </p>
          ) : (
            <p className="text-sm leading-relaxed text-[var(--muted)]">
              <Link className="font-semibold text-[var(--signal)] hover:underline" to="/source-control#github">Connect GitHub</Link> to see its tests here, and whether it is merged.
            </p>
          )}
        </Part>
      ) : null}

      {item.description?.trim() ? (
        <Part title="Description">
          <p className="whitespace-pre-wrap text-sm leading-relaxed">{item.description}</p>
        </Part>
      ) : null}

      {waits.length + met.length + neededBy.length > 0 ? (
        <Part title="Other work">
          <ul className="space-y-1 text-sm">
            {waits.map((work) => other(work, 'has to be finished first'))}
            {met.map((work) => other(work, 'had to be finished first, and is'))}
            {neededBy.map((work) => other(work, item.reportedState !== 'Completed' && work.reportedState === 'NotStarted' ? 'waits for this' : 'builds on this'))}
          </ul>
        </Part>
      ) : null}

      <AgentBundle key={item.id} workItemId={item.id} />

      <Part title="What happened">
        {history === null ? (
          <p className="text-sm text-[var(--muted)]">Loading…</p>
        ) : history.length === 0 ? (
          <p className="text-sm text-[var(--muted)]">Nothing yet.</p>
        ) : (
          <ol className="space-y-2">
            {history.map((event) => (
              <li key={event.id} className="text-sm">
                <span className="font-semibold">{event.who}</span> {event.what}{' '}
                <span className="text-xs text-[var(--muted)]">{formatWhen(event.at)}</span>
                {event.reason ? <p className="text-xs leading-relaxed text-[var(--muted)]">{event.reason}</p> : null}
              </li>
            ))}
          </ol>
        )}
      </Part>

      <OtherActions item={item} status={status} act={act} />
    </article>
  );
}

function Part({ title, children }: { title: string; children: ReactNode }) {
  return (
    <section className="mt-5">
      <h4 className="text-[11px] font-semibold uppercase tracking-wide text-[var(--muted)]">{title}</h4>
      <div className="mt-1.5">{children}</div>
    </section>
  );
}

/** The design item the work was approved for: what it says, and how to tell that the work is right. */
function Basis({ basis, revisionId }: { basis: KnowledgeItem; revisionId: string }) {
  const { tenantId, live } = useWorkspace();
  const templates = useTemplates();
  const [content, setContent] = useState<unknown>(null);

  useEffect(() => {
    if (!live || !tenantId) return;
    let cancelled = false;
    setContent(null);
    apiFetch<KnowledgeRevision[]>(`/tenants/${tenantId}/knowledge/${basis.id}/revisions`)
      .then((revisions) => {
        const raw = (Array.isArray(revisions) ? revisions : []).find((revision) => revision.id === revisionId)?.content;
        if (!cancelled && raw) setContent(JSON.parse(raw));
      })
      .catch(() => undefined);
    return () => {
      cancelled = true;
    };
  }, [live, tenantId, basis.id, revisionId]);

  const criteria = useMemo(() => criteriaOf(content), [content]);
  const gist = basis.description?.trim() || gistOf(content);
  const changed = Boolean(basis.currentRevisionId) && basis.currentRevisionId !== revisionId;
  return (
    <li className="rounded-xl border border-[var(--line)] bg-white px-4 py-3">
      <Link className="text-sm font-semibold text-[var(--signal)] hover:underline" to={`/knowledge?item=${basis.id}`}>{basis.title}</Link>
      <span className="mt-1 flex flex-wrap items-center gap-2">
        <KnowledgeKindMark typeId={basis.typeId} templates={templates} />
        <span className="font-mono text-xs text-[var(--muted)]">{basis.key}</span>
      </span>
      {gist ? <p className="mt-1 text-sm leading-relaxed">{gist}</p> : null}
      {criteria.length > 0 ? (
        <div className="mt-2">
          <p className="text-xs font-semibold">It is right when:</p>
          <ul className="mt-1 space-y-1">
            {criteria.map((criterion) => (
              <li key={criterion} className="flex gap-2 text-sm leading-relaxed">
                <span aria-hidden="true" className="text-[var(--muted)]">•</span>
                <span>{criterion}</span>
              </li>
            ))}
          </ul>
        </div>
      ) : content !== null && basis.typeId === 'requirements.functional' ? (
        // A design agent writes them and a person approves them, so that there is something to check the work against (ADR-005).
        <p className="mt-2 text-xs leading-relaxed text-amber-900">No criteria. Ask the design agent to write them in this requirement.</p>
      ) : null}
      {changed ? (
        <p className="mt-2 rounded-lg bg-amber-50 px-2.5 py-2 text-xs leading-relaxed text-amber-900">
          This was changed after the work was planned. The work still follows the earlier version shown here.{' '}
          <Link className="font-semibold underline" to="/plan-outline">Link it to the newer one</Link> if it should change too.
        </p>
      ) : null}
    </li>
  );
}

type Act = (action: string, body: Record<string, unknown>, method?: string) => Promise<boolean>;

/** The one decision this work waits for, where the reader already is. */
function NextStep({ item, status, act, finish }: { item: WorkItem; status: WorkStatus; act: Act; finish: ((reason: string) => Promise<boolean>) | null }) {
  switch (status.next) {
    case 'check':
      return (
        <Decide
          key={`${item.id}-check`}
          label="What did you look at, and what did you find?"
          hint={`Compare it with “It is right when” below. Your words stay in the history.${finish ? ' If it is right, this also approves it.' : ''}`}
          choices={[
            { text: finish ? 'It is right, approve it' : 'It is right', primary: true, go: finish ?? ((reason) => act('verify', { reason })) },
            { text: 'Send it back', go: (reason) => act('send-back', { reason }) },
          ]}
        />
      );
    case 'approve':
      return (
        <Decide
          key={`${item.id}-approve`}
          label="Why do you approve it, or not?"
          hint="Your words stay in the history."
          choices={[
            { text: 'Approve', primary: true, go: (reason) => act('approve', { reason }) },
            { text: 'Send it back', go: (reason) => act('send-back', { reason }) },
          ]}
        />
      );
    case 'sendBack':
      return (
        <Decide
          key={`${item.id}-back`}
          label="What should whoever takes it next know?"
          choices={[{ text: 'Put it back for an agent', primary: true, go: (reason) => act('send-back', { reason }) }]}
        />
      );
    case 'release':
      return (
        <Decide
          key={`${item.id}-release`}
          label="Why do you take it away?"
          hint="Whoever has it now loses it, and any agent can start on it."
          choices={[{ text: 'Release it for another agent', primary: true, go: (reason) => act('release', { reason }) }]}
        />
      );
    default:
      return null;
  }
}

/** What is possible but seldom needed, out of the way. */
function OtherActions({ item, status, act }: { item: WorkItem; status: WorkStatus; act: Act }) {
  const { live } = useWorkspace();
  const choices: { text: string; go: (reason: string) => Promise<boolean> }[] = [];
  if (status.group === 'progress' && status.next !== 'release') choices.push({ text: 'Take it away and release it', go: (reason) => act('release', { reason }) });
  if (['progress', 'ready', 'waiting'].includes(status.group)) choices.push({ text: 'Mark it as finished', go: (reason) => act('report', { state: 'Completed', reason }) });
  if (status.group === 'cancelled') choices.push({ text: 'Bring it back into the plan', go: (reason) => act('planned-state', { state: 'Planned', reason }, 'PATCH') });
  else if (item.reportedState !== 'Completed') choices.push({ text: 'Cancel it', go: (reason) => act('planned-state', { state: 'Cancelled', reason }, 'PATCH') });
  if (!live || choices.length === 0) return null;
  return (
    <details className="mt-5 rounded-xl border border-[var(--line)] px-4 py-3">
      <summary className="cursor-pointer text-sm font-semibold">More you can do</summary>
      <p className="mt-1 text-xs leading-relaxed text-[var(--muted)]">
        Agents report what they build themselves. If you mark something as finished, someone else has to check it.
      </p>
      <Decide key={`${item.id}-more`} label="Why?" hint="Your words stay in the history." choices={choices} />
    </details>
  );
}

function Decide({
  label,
  hint,
  choices,
}: {
  label: string;
  hint?: string;
  choices: { text: string; primary?: boolean; go: (reason: string) => Promise<boolean> }[];
}) {
  const { busy, live } = useWorkspace();
  const [reason, setReason] = useState('');
  const missing = reason.trim().length === 0;
  return (
    <div className="mt-3">
      <label className="block text-xs font-semibold">
        {label}
        <textarea className="field mt-1 w-full bg-white font-normal text-[var(--ink)]" rows={2} maxLength={1000} value={reason} onChange={(event) => setReason(event.target.value)} />
      </label>
      {hint ? <p className="mt-1 text-xs opacity-80">{hint}</p> : null}
      <div className="mt-2 flex flex-wrap gap-2">
        {choices.map((choice) => (
          <button
            key={choice.text}
            type="button"
            className={`btn ${choice.primary ? 'btn-primary' : 'btn-ghost bg-white'}`}
            disabled={!live || busy || missing}
            title={missing ? 'Write a few words first' : undefined}
            onClick={async () => {
              if (await choice.go(reason.trim())) setReason('');
            }}
          >
            {choice.text}
          </button>
        ))}
      </div>
    </div>
  );
}
