import { FormEvent, useCallback, useEffect, useState } from 'react';
import { apiFetch } from '../../lib/api';
import { formatWhen } from '../../lib/format';
import { watchesPushes } from '../../lib/sourceControl';
import type { AgentControl, ConnectedRepository, SourceControlRules } from '../../lib/types';
import { useActHere } from '../../lib/useActHere';
import { useWorkspace } from '../../workspace/WorkspaceContext';
import { Panel } from '../Panel';

const MODE_WORDS: Record<string, string> = { Off: 'Off', Watch: 'Watch: show it, never block', Enforce: 'Enforce: stop it' };
/** For two of them the general words do not say what happens. */
const OWN_WORDS: Record<string, Record<string, string>> = {
  AgentPointers: { Enforce: 'Enforce: wait until I accept' },
  ChangeSetsFromGitHub: { Watch: 'On' },
};
const modeWords = (control: string, mode: string) => OWN_WORDS[control]?.[mode] ?? MODE_WORDS[mode] ?? mode;

/** What the project asks of agents on GitHub. Everybody can read it. Only an Owner or Admin can change it, and the server checks that. */
export function ControlsSection({ base, connections, nameOf, onWatching }: {
  base: string;
  /** Null while they are not known. What a rule needs can depend on them. */
  connections: ConnectedRepository[] | null;
  nameOf: (id?: string | null) => string;
  /** Says whether a rule about pushes is on. */
  onWatching: (watching: boolean) => void;
}) {
  const { live: connected, project } = useWorkspace();
  // Everybody may read the rules. Only an Owner or Admin changes them.
  const live = connected && project?.mayManage !== false;
  const { act, busy, refused } = useActHere();
  const [rules, setRules] = useState<SourceControlRules | null | 'unread'>(null);
  const [chosen, setChosen] = useState<Record<string, string>>({});
  const [reason, setReason] = useState('');

  const load = useCallback(async () => {
    setRules(await apiFetch<SourceControlRules>(`${base}/source-control/policy`).then((answer) => (Array.isArray(answer?.controls) ? answer : 'unread' as const), () => 'unread' as const));
  }, [base]);
  // Connecting a repository, or allowing the names of files, makes more rules available.
  const offers = (connections ?? []).map((entry) => `${entry.id}:${entry.changedPaths === true}`).join();
  useEffect(() => void load(), [load, offers]);
  useEffect(() => {
    if (rules && rules !== 'unread') onWatching(watchesPushes(rules));
  }, [rules, onWatching]);

  const title = 'Agent controls';
  const subtitle = 'What you ask of agents when they use GitHub. Agents are told the rules, and every change is kept with its reason.';
  if (rules === null) return <Panel title={title} subtitle={subtitle}><p className="px-5 py-5 text-sm text-[var(--muted)]" role="status">Loading…</p></Panel>;
  if (rules === 'unread') return <Panel title={title} subtitle={subtitle}><p className="px-5 py-5 text-sm text-[var(--danger)]" role="alert">The rules could not be read. Reload the page to try again.</p></Panel>;

  const ready = rules.controls.filter((control) => control.modes.length > 1);
  const later = rules.controls.filter((control) => control.modes.length <= 1);
  const modeOf = (control: AgentControl) => chosen[control.control] ?? control.mode;
  const changes = Object.fromEntries(ready.filter((control) => modeOf(control) !== control.mode).map((control) => [control.control, modeOf(control)]));
  const changed = Object.keys(changes).length > 0;
  const version = rules.version;

  async function save(event: FormEvent) {
    event.preventDefault();
    const saved = await act('rules', () => apiFetch<SourceControlRules>(`${base}/source-control/policy`, {
      method: 'PUT', body: JSON.stringify({ expectedVersion: version, modes: changes, reason: reason.trim() }),
    }));
    if (!saved) return;
    setRules(saved);
    setChosen({});
    setReason('');
  }

  return (
    <Panel title={title} subtitle={subtitle}>
      {watchesPushes(rules) && connections && connections.length > 0 && !connections.some((entry) => entry.lastPushAt) ? (
        <p className="mx-5 mt-4 rounded-lg bg-amber-50 px-3 py-2 text-sm text-amber-900" role="status">
          GitHub has not told about any push yet. At GitHub, open the webhook for DevWeave and tick <strong>Pushes</strong>. Until then these rules see nothing.
        </p>
      ) : null}
      <form onSubmit={(event) => void save(event)}>
        <ul className="divide-y divide-[var(--line)]">
          {ready.map((control) => (
            <li key={control.control} className="gap-x-6 px-5 py-4 text-sm sm:flex sm:items-start sm:justify-between">
              <div className="min-w-0 max-w-2xl">
                <p className="font-semibold" id={`control-${control.control}`}>{control.name}</p>
                <p className="mt-0.5 leading-relaxed text-[var(--muted)]">{control.says}{control.needs ? ` ${control.needs}` : ''}</p>
              </div>
              <div className="mt-2 shrink-0 sm:mt-0 sm:w-64">
                <select className="field w-full" aria-labelledby={`control-${control.control}`} value={modeOf(control)} disabled={!live || busy} onChange={(event) => setChosen({ ...chosen, [control.control]: event.target.value })}>
                  {control.modes.map((mode) => <option key={mode} value={mode}>{modeWords(control.control, mode)}</option>)}
                </select>
              </div>
            </li>
          ))}
        </ul>
        {changed ? (
          <div className="space-y-3 border-t border-[var(--line)] px-5 py-4">
            <label className="block text-xs font-semibold">
              Why do you change this?
              <input className="field mt-1 w-full font-normal" value={reason} maxLength={500} autoComplete="off" onChange={(event) => setReason(event.target.value)} />
            </label>
            <div className="flex flex-wrap gap-2">
              <button type="submit" className="btn btn-primary" disabled={!live || busy || !reason.trim()}>Save</button>
              <button type="button" className="btn btn-ghost" disabled={busy} onClick={() => setChosen({})}>Cancel</button>
            </div>
          </div>
        ) : null}
        <div className="px-5">{refused('rules')}</div>
      </form>
      {later.length > 0 ? (
        <details className="border-t border-[var(--line)] px-5 py-4 text-sm">
          <summary className="cursor-pointer font-semibold">{later.length} not available yet</summary>
          <ul className="mt-2 space-y-2 text-[var(--muted)]">
            {later.map((control) => <li key={control.control}><span className="font-semibold text-[var(--ink)]">{control.name}.</span> {control.says} {control.needs}</li>)}
          </ul>
        </details>
      ) : null}
      {rules.history.length > 0 ? (
        <details className="border-t border-[var(--line)] px-5 py-4 text-sm">
          <summary className="cursor-pointer font-semibold">History</summary>
          <ol className="mt-2 space-y-2 text-[var(--muted)]">
            {rules.history.map((entry) => (
              <li key={entry.version} className="break-words">
                <span className="font-semibold text-[var(--ink)]">Version {entry.version}</span>, {formatWhen(entry.changedAt)}, {nameOf(entry.changedBy)}: {entry.reason}
                <span className="block text-xs">
                  {Object.entries(entry.modes).map(([control, mode]) => `${rules.controls.find((known) => known.control === control)?.name ?? control}: ${control === 'ChangeSetsFromGitHub' ? 'On' : mode}`).join(' · ') || 'Everything off'}
                </span>
              </li>
            ))}
          </ol>
        </details>
      ) : null}
    </Panel>
  );
}
