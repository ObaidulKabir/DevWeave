import { FormEvent, useCallback, useEffect, useRef, useState } from 'react';
import { useLocation } from 'react-router-dom';
import { apiFetch, publicApiOrigin } from '../lib/api';
import type { ConnectedRepository } from '../lib/types';
import { useActHere } from '../lib/useActHere';
import { whenWords } from '../lib/workStatus';
import { useWorkspace } from '../workspace/WorkspaceContext';
import { Panel } from './Panel';

const WAITING_MS = 5_000;

/** Connects a project to GitHub, so that pull requests and their tests show up next to the work. */
export function RepositorySettingsPanel({ onLoaded }: { onLoaded?: (repositories: ConnectedRepository[]) => void }) {
  const { tenantId, project, live } = useWorkspace();
  const { act, busy, refused } = useActHere();
  const { hash } = useLocation();
  const panel = useRef<HTMLDivElement>(null);
  const base = `/tenants/${tenantId}/projects/${project?.id}/repositories`;
  const ready = Boolean(live && tenantId && project?.id);
  const [repositories, setRepositories] = useState<ConnectedRepository[] | null>(null);
  const [name, setName] = useState('');
  /** The secret of the repository that was just connected. It is nowhere else, so it lives here until the page is left. */
  const [fresh, setFresh] = useState<{ id: string; secret: string } | null>(null);
  /** Both of these stop something that works, so the reader is asked first. */
  const [asking, setAsking] = useState<{ id: string; to: 'disconnect' | 'renew' } | null>(null);

  useEffect(() => {
    if (hash === '#github') panel.current?.scrollIntoView?.({ block: 'center' });
  }, [hash]);

  const load = useCallback(async () => {
    const list = await apiFetch<ConnectedRepository[]>(base).catch(() => null);
    if (!Array.isArray(list)) return;
    setRepositories(list);
    onLoaded?.(list);
  }, [base, onLoaded]);

  useEffect(() => {
    setRepositories(null);
    setFresh(null);
    setAsking(null);
    if (ready) void load();
  }, [ready, load]);

  // Somebody is setting it up at GitHub right now, and wants to see that it worked.
  const waiting = Boolean(fresh && repositories?.some((entry) => entry.id === fresh.id && !entry.lastHeardAt));
  useEffect(() => {
    if (!waiting) return;
    const timer = window.setInterval(() => void load(), WAITING_MS);
    return () => window.clearInterval(timer);
  }, [waiting, load]);

  /** `at` is the repository that is set up again, or the form for a new one. */
  async function connect(repository: string, at = 'new') {
    setAsking(null);
    const connected = await act(at, () =>
      apiFetch<{ repository: ConnectedRepository; secret: string }>(base, { method: 'POST', body: JSON.stringify({ repository }) }),
    );
    if (!connected) return;
    setFresh({ id: connected.repository.id, secret: connected.secret });
    setName('');
    await load();
  }

  async function allow(entry: ConnectedRepository, change: { pullRequestTitles?: boolean; changedPaths?: boolean }) {
    const body = { pullRequestTitles: entry.pullRequestTitles === true, changedPaths: entry.changedPaths === true, ...change };
    await act(entry.id, () => apiFetch(`${base}/${entry.id}/allowed-data`, { method: 'PUT', body: JSON.stringify(body) }));
    await load();
  }

  async function disconnect(id: string) {
    setAsking(null);
    await act(id, () => apiFetch(`${base}/${id}`, { method: 'DELETE' }));
    await load();
  }

  function submit(event: FormEvent) {
    event.preventDefault();
    if (name.trim()) void connect(name.trim());
  }

  return (
    <div ref={panel} id="github">
      <Panel title="GitHub" subtitle={`Shows pull requests and their tests next to the work of ${project?.name ?? 'this project'}. DevWeave never reads your code.`}>
        <div className="space-y-4 px-5 py-5">
          {repositories?.map((entry) => (
            <section key={entry.id} className="rounded-xl border border-[var(--line)] bg-white px-4 py-3" aria-label={entry.repository}>
              <div className="flex flex-wrap items-center justify-between gap-2">
                <div>
                  <a className="text-sm font-semibold text-[var(--signal)] hover:underline" href={`https://github.com/${entry.repository}`} target="_blank" rel="noreferrer">{entry.repository}</a>
                  <p className="text-sm text-[var(--muted)]" role="status">
                    {entry.lastHeardAt ? `It works. GitHub last wrote ${whenWords(entry.lastHeardAt)}.` : 'GitHub has not written yet.'}
                  </p>
                </div>
                <div className="flex flex-wrap gap-2">
                  {asking?.id === entry.id ? (
                    <>
                      {asking.to === 'disconnect' ? (
                        <button type="button" className="btn btn-primary" disabled={busy} onClick={() => void disconnect(entry.id)}>Yes, disconnect</button>
                      ) : (
                        <button type="button" className="btn btn-primary" disabled={busy} onClick={() => void connect(entry.repository, entry.id)}>Yes, make a new secret</button>
                      )}
                      <button type="button" className="btn btn-ghost" onClick={() => setAsking(null)}>Keep it as it is</button>
                    </>
                  ) : (
                    <>
                      {fresh?.id === entry.id ? null : (
                        <button type="button" className="btn btn-ghost" disabled={busy} onClick={() => setAsking({ id: entry.id, to: 'renew' })}>Set it up again</button>
                      )}
                      <button type="button" className="btn btn-ghost" disabled={busy} onClick={() => setAsking({ id: entry.id, to: 'disconnect' })}>Disconnect</button>
                    </>
                  )}
                </div>
              </div>
              {asking?.id === entry.id ? (
                <p className="mt-2 text-sm text-[var(--muted)]">
                  {asking.to === 'disconnect'
                    ? 'DevWeave stops listening. What GitHub said before stays. Delete the webhook at GitHub as well.'
                    : 'The present secret stops working at once. Until you have pasted the new one at GitHub, nothing new arrives.'}
                </p>
              ) : null}
              <label className="mt-3 flex items-start gap-2 text-sm">
                <input type="checkbox" className="mt-1" checked={entry.pullRequestTitles === true} disabled={!ready || busy} onChange={(event) => void allow(entry, { pullRequestTitles: event.target.checked })} />
                <span>
                  <span className="font-semibold">Read pull request titles</span>
                  <span className="block text-[var(--muted)]">
                    DevWeave then keeps each title and finds work by it too. Otherwise only the branch name counts, and no title is kept.
                  </span>
                </span>
              </label>
              <label className="mt-3 flex items-start gap-2 text-sm">
                <input type="checkbox" className="mt-1" checked={entry.changedPaths === true} disabled={!ready || busy} onChange={(event) => void allow(entry, { changedPaths: event.target.checked })} />
                <span>
                  <span className="font-semibold">Read the names of changed files</span>
                  <span className="block text-[var(--muted)]">
                    Only the names, never what is in the files. DevWeave needs them to see whether an agent stays inside the scope of its lease. Turned off again, names that were kept are forgotten.
                  </span>
                </span>
              </label>
              {refused(entry.id)}
              {fresh?.id === entry.id && !entry.lastHeardAt ? <Steps repository={entry} secret={fresh.secret} /> : null}
            </section>
          ))}

          <form className="flex flex-wrap items-end gap-2" onSubmit={submit}>
            <label className="min-w-0 grow basis-56 text-xs font-semibold">
              {repositories?.length ? 'Connect another repository' : 'Which repository do the agents work in?'}
              <input className="field mt-1 w-full font-normal" value={name} placeholder="owner/name, or its address on github.com" maxLength={300} autoComplete="off" onChange={(event) => setName(event.target.value)} />
            </label>
            <button type="submit" className="btn btn-primary" disabled={!ready || busy || !name.trim()}>Connect</button>
          </form>
          {refused('new')}

          <details className="text-sm text-[var(--muted)]">
            <summary className="cursor-pointer font-semibold text-[var(--ink)]">How a pull request finds its work</summary>
            <p className="mt-1 leading-relaxed">
              Its branch name has to contain the work&rsquo;s key, for example <span className="font-mono">feature/W-12-checkout</span>. Where titles are read, the title
              counts too. Agents are told so when they take work. Pull requests from forks are not shown, because anybody can open one.
            </p>
            <p className="mt-1 leading-relaxed">
              Branch names and titles pass the same content policy as everything else DevWeave takes in. One with a secret or code in it is not kept, and finds no work.
            </p>
          </details>
        </div>
      </Panel>
    </div>
  );
}

/** What to do at GitHub, with everything there is to paste. */
function Steps({ repository, secret }: { repository: ConnectedRepository; secret: string }) {
  const address = `${publicApiOrigin()}${repository.path}`;
  const local = /^https?:\/\/(localhost|127\.|\[::1\])/.test(address);
  return (
    <div className="mt-3 border-t border-[var(--line)] pt-3">
      <p className="text-sm font-semibold">Now tell GitHub where to write</p>
      {local ? (
        <p className="mt-1 rounded-lg bg-amber-50 px-3 py-2 text-sm text-amber-900">This DevWeave runs on your own computer, and GitHub cannot reach it there. Do this on the server that people use.</p>
      ) : null}
      <ol className="mt-2 list-decimal space-y-3 pl-5 text-sm leading-relaxed">
        <li>
          Open <a className="font-semibold text-[var(--signal)] hover:underline" href={`https://github.com/${repository.repository}/settings/hooks/new`} target="_blank" rel="noreferrer">a new webhook for {repository.repository}</a>.
          You have to be an admin of the repository. If it already has a webhook for DevWeave, open that one and replace its address and secret.
        </li>
        <li><Paste label="Payload URL" value={address} /></li>
        <li>Content type: choose <strong>application/json</strong>.</li>
        <li>
          <Paste label="Secret" value={secret} />
          <span className="text-xs text-[var(--muted)]">It is shown only now. If you lose it, set the repository up again.</span>
        </li>
        <li>Choose <strong>Let me select individual events</strong>. Tick <strong>Pull requests</strong>, <strong>Check runs</strong>, <strong>Statuses</strong> and <strong>Pushes</strong>. DevWeave keeps nothing of a push unless a rule under Agent controls needs it.</li>
        <li>Press <strong>Add webhook</strong>. GitHub writes at once, and this page shows it.</li>
      </ol>
    </div>
  );
}

function Paste({ label, value }: { label: string; value: string }) {
  const [copied, setCopied] = useState<'yes' | 'no' | null>(null);
  async function copy() {
    try {
      await navigator.clipboard.writeText(value);
      setCopied('yes');
    } catch {
      setCopied('no');
    }
  }
  return (
    <label className="block">
      {label}
      <span className="mt-1 flex gap-2">
        <input className="field min-w-0 flex-1 font-mono text-xs" readOnly value={value} onFocus={(event) => event.target.select()} />
        <button type="button" className="btn btn-ghost shrink-0" onClick={() => void copy()} aria-label={`Copy ${label}`}>{copied === 'yes' ? 'Copied' : 'Copy'}</button>
      </span>
      {copied === 'no' ? <span className="text-xs text-amber-800">Copying is blocked. Select the text and copy it yourself.</span> : null}
    </label>
  );
}
