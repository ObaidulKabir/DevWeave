import { Deciders } from '../Deciders';
import { FormEvent, useState } from 'react';
import { apiFetch } from '../../lib/api';
import { formatWhen } from '../../lib/format';
import { gitHubCommit, gitHubRepository, groupPointers, webAddress } from '../../lib/sourceControl';
import { useActHere } from '../../lib/useActHere';
import type { Campaign, CodebaseTarget, ConnectedRepository, IntegrationEntry, ProjectReference } from '../../lib/types';
import { useWorkspace } from '../../workspace/WorkspaceContext';
import { EmptyState, Panel } from '../Panel';
import { RepositorySettingsPanel } from '../RepositorySettingsPanel';
import { StateBadge } from '../StateBadge';
import { CommitLink } from './CommitLink';

/** A project can also refer to a database or a service. Those have nothing to do with source control. */
const CODE_REFERENCES: Record<string, string> = { Repository: 'Repository', Commit: 'Commit', PullRequest: 'Pull request', Pipeline: 'Pipeline', TestRun: 'Test run', Release: 'Release' };

export function RepositoriesSection({ pointers, campaigns, references, integrations, base, nameOf, onChanged, onConnections }: {
  /** Null when they could not be read. */
  pointers: CodebaseTarget[] | null;
  campaigns: Campaign[];
  references: ProjectReference[];
  integrations: IntegrationEntry[];
  base: string;
  nameOf: (id?: string | null) => string;
  onChanged: () => Promise<void>;
  onConnections: (repositories: ConnectedRepository[]) => void;
}) {
  const { live } = useWorkspace();
  const { act, busy, refused } = useActHere();
  const groups = groupPointers(pointers ?? []);
  const codeReferences = references.filter((entry) => entry.type in CODE_REFERENCES);

  async function change(id: string, action: 'accept' | 'retire' | 'restore' | 'primary') {
    await act(id, () => apiFetch(`${base}/coordination/codebase-targets/${id}/${action}`, { method: 'POST' }));
    await onChanged();
  }

  function usedBy(id: string) {
    const count = campaigns.filter((campaign) => campaign.pins?.some((pin) => pin.codebaseTargetId === id)).length;
    return count === 0 ? '' : `, used by ${count} ${count === 1 ? 'campaign' : 'campaigns'}`;
  }

  const where = (pointer: CodebaseTarget) => (
    <>{pointer.targetBranch} at <CommitLink sha={pointer.baseCommitSha} href={gitHubCommit(pointer.provider, pointer.repositoryId, pointer.baseCommitSha)} /></>
  );

  return (
    <div className="space-y-6">
      <Panel title="Repositories" subtitle="Where the code lives. Each entry is a branch and a commit that a campaign can start from. DevWeave keeps no code.">
        {pointers === null ? (
          <p className="px-5 py-5 text-sm text-[var(--danger)]" role="alert">The repositories could not be read. Reload the page to try again.</p>
        ) : groups.length === 0 ? (
          <EmptyState label="No repository yet. An agent adds one when it connects, or you add it below." />
        ) : (
          <ul className="divide-y divide-[var(--line)]">
            {groups.map((group) => {
              const address = gitHubRepository(group.provider, group.repositoryId);
              return (
                <li key={group.key} className="px-5 py-4" aria-label={group.repositoryId}>
                  <h3 className="break-words text-sm font-semibold">
                    {address ? <a className="text-[var(--signal)] hover:underline" href={address} target="_blank" rel="noreferrer">{group.repositoryId}</a> : `${group.provider}: ${group.repositoryId}`}
                  </h3>
                  {group.waiting.length > 0 ? (
                    <ul className="mt-2 space-y-2" aria-label="Waiting for you">
                      {group.waiting.map((pointer) => (
                        <li key={pointer.id} className="flex flex-wrap items-center justify-between gap-x-4 gap-y-2 rounded-xl border border-amber-300 bg-amber-50 px-4 py-3 text-sm">
                          <div className="min-w-0">
                            <p className="break-words">{where(pointer)}</p>
                            <p className="mt-0.5 text-xs">{nameOf(pointer.addedByAgent)} added this {formatWhen(pointer.createdAt)}. No campaign can start from it until an Owner or Admin accepts it.</p>
                          </div>
                          <Deciders instead={null}>
                            <div className="flex flex-wrap gap-2">
                              <button type="button" className="btn btn-primary" disabled={!live || busy} onClick={() => void change(pointer.id, 'accept')}>Accept</button>
                              <button type="button" className="btn btn-ghost" disabled={!live || busy} onClick={() => void change(pointer.id, 'retire')}>Decline</button>
                            </div>
                          </Deciders>
                          {refused(pointer.id)}
                        </li>
                      ))}
                    </ul>
                  ) : null}
                  <ul className="mt-2 space-y-2">
                    {group.pointers.map((pointer) => (
                      <li key={pointer.id} className="flex flex-wrap items-center justify-between gap-x-4 gap-y-2 rounded-xl border border-[var(--line)] bg-white px-4 py-3 text-sm">
                        <div className="min-w-0">
                          <p className="break-words">
                            {where(pointer)}
                            {pointer.isPrimary ? <span className="ml-2 rounded-full bg-teal-50 px-2 py-0.5 text-xs font-semibold text-[var(--signal)]">Primary</span> : null}
                          </p>
                          <p className="mt-0.5 text-xs text-[var(--muted)]">Added {formatWhen(pointer.createdAt)}{pointer.addedByAgent ? ` by ${nameOf(pointer.addedByAgent)}` : ''}{usedBy(pointer.id)}</p>
                          {pointer.needsLook ? <p className="mt-0.5 text-xs font-semibold text-amber-800">An agent added this. Is it the right one?</p> : null}
                        </div>
                        <Deciders instead={null}>
                          <div className="flex flex-wrap gap-2">
                            {pointer.needsLook ? (
                              <button type="button" className="btn btn-ghost" disabled={!live || busy} onClick={() => void change(pointer.id, 'accept')}>It is right</button>
                            ) : null}
                            {pointer.isPrimary ? null : (
                              <button type="button" className="btn btn-ghost" disabled={!live || busy} onClick={() => void change(pointer.id, 'primary')}>Make primary</button>
                            )}
                            <button type="button" className="btn btn-ghost" disabled={!live || busy} onClick={() => void change(pointer.id, 'retire')}>Retire</button>
                          </div>
                        </Deciders>
                        {refused(pointer.id)}
                      </li>
                    ))}
                  </ul>
                  {group.pointers.length === 0 && group.waiting.length === 0 ? <p className="mt-1 text-sm text-[var(--muted)]">Everything here is retired, so no campaign can start from this repository.</p> : null}
                  {group.retired.length > 0 ? (
                    <details className="mt-2 text-sm text-[var(--muted)]" open={group.pointers.length === 0 && group.waiting.length === 0}>
                      <summary className="cursor-pointer">{group.retired.length} retired</summary>
                      <ul className="mt-2 space-y-2">
                        {group.retired.map((pointer) => (
                          <li key={pointer.id} className="flex flex-wrap items-center justify-between gap-2 px-4">
                            <span className="min-w-0 break-words">{where(pointer)}, retired {formatWhen(pointer.retiredAt)}{usedBy(pointer.id)}</span>
                            <Deciders instead={null}>
                              <button type="button" className="btn btn-ghost" disabled={!live || busy} onClick={() => void change(pointer.id, 'restore')}>Bring back</button>
                            </Deciders>
                            {refused(pointer.id)}
                          </li>
                        ))}
                      </ul>
                    </details>
                  ) : null}
                </li>
              );
            })}
          </ul>
        )}
        <AddPointer base={base} onAdded={onChanged} />
        <details className="border-t border-[var(--line)] px-5 py-4 text-sm text-[var(--muted)]">
          <summary className="cursor-pointer font-semibold text-[var(--ink)]">What primary and retire do</summary>
          <p className="mt-1 max-w-3xl leading-relaxed">
            The <strong>primary</strong> entry is the one to start from when a repository has several. A <strong>retired</strong> one starts no new campaign, and agents no longer see
            it. Campaigns that already use it keep their commit. A project Owner or Admin decides this, and each change is in the audit log.
          </p>
        </details>
      </Panel>

      <RepositorySettingsPanel onLoaded={onConnections} />

      {codeReferences.length > 0 || integrations.length > 0 ? (
        <Panel title="On record elsewhere" subtitle="Project references, and this project’s entries in the workspace’s integration registry.">
          <ul className="divide-y divide-[var(--line)] text-sm">
            {codeReferences.map((entry) => {
              const address = webAddress(entry.url);
              return (
                <li key={entry.id} className="flex flex-wrap items-baseline gap-x-2 px-5 py-3">
                  <span className="text-[var(--muted)]">{CODE_REFERENCES[entry.type]}</span>
                  {address ? (
                    <a className="break-all font-semibold text-[var(--signal)] hover:underline" href={address} target="_blank" rel="noreferrer">{entry.externalId}</a>
                  ) : <span className="break-all font-semibold">{entry.externalId}</span>}
                </li>
              );
            })}
            {integrations.map((entry) => (
              <li key={entry.id} className="px-5 py-3">
                <div className="flex flex-wrap items-center gap-2">
                  <span className="text-[var(--muted)]">Integration</span>
                  <span className="break-all font-semibold">{entry.provider}, {entry.scope.replace(/^project:[0-9a-f-]+\/(repo:)?/i, '')}</span>
                  <StateBadge value={entry.status} />
                </div>
                <details className="mt-1 text-xs text-[var(--muted)]">
                  <summary className="cursor-pointer">What it may send, and its credential</summary>
                  <p className="mt-1 break-words font-mono">{entry.allowedMetadataFields.join(', ') || 'nothing'}</p>
                  <p className="mt-1 break-words">
                    {entry.credentialReference ? <>Credential reference: <span className="font-mono">{entry.credentialReference}</span></> : 'A person typed the credential reference, so it is not shown.'}
                  </p>
                </details>
              </li>
            ))}
          </ul>
        </Panel>
      ) : null}
    </div>
  );
}

const EMPTY = { repositoryId: '', targetBranch: 'main', baseCommitSha: '' };

/** Agents add their repository when they connect, so doing it by hand is the exception and stays folded. */
function AddPointer({ base, onAdded }: { base: string; onAdded: () => Promise<void> }) {
  const { live } = useWorkspace();
  const { act, busy, refused } = useActHere();
  const [open, setOpen] = useState(false);
  const [form, setForm] = useState(EMPTY);
  const ready = Object.values(form).every((value) => value.trim());

  async function submit(event: FormEvent) {
    event.preventDefault();
    if (!ready) return;
    const added = await act('add', () =>
      apiFetch<{ id: string }>(`${base}/coordination/codebase-targets`, {
        method: 'POST',
        body: JSON.stringify({ provider: 'github', repositoryId: form.repositoryId.trim(), targetBranch: form.targetBranch.trim(), baseCommitSha: form.baseCommitSha.trim() }),
      }),
    );
    if (!added) return;
    setForm(EMPTY);
    setOpen(false);
    await onAdded();
  }

  if (!open) {
    return (
      <div className="border-t border-[var(--line)] px-5 py-4">
        <button type="button" className="btn btn-ghost" disabled={!live} onClick={() => setOpen(true)}>Add one by hand</button>
      </div>
    );
  }
  const field = (key: keyof typeof EMPTY, label: string, placeholder: string, limit: number) => (
    <label className="min-w-0 grow basis-44 text-xs font-semibold">
      {label}
      <input className="field mt-1 w-full font-normal" value={form[key]} placeholder={placeholder} maxLength={limit} autoComplete="off" onChange={(event) => setForm({ ...form, [key]: event.target.value })} />
    </label>
  );
  return (
    <form className="space-y-3 border-t border-[var(--line)] px-5 py-4" onSubmit={(event) => void submit(event)}>
      <div className="flex flex-wrap gap-3">
        {field('repositoryId', 'GitHub repository', 'owner/name', 300)}
        {field('targetBranch', 'Branch', 'main', 120)}
        {field('baseCommitSha', 'Commit', '7 to 40 characters', 40)}
      </div>
      <div className="flex flex-wrap gap-2">
        <button type="submit" className="btn btn-primary" disabled={!live || busy || !ready}>Add</button>
        <button type="button" className="btn btn-ghost" onClick={() => setOpen(false)}>Cancel</button>
      </div>
      {refused('add')}
    </form>
  );
}
