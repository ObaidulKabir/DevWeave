import { FormEvent, ReactNode, useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { Link, useSearchParams } from 'react-router-dom';
import { useAuth } from '../auth/AuthContext';
import { ConfirmDialog } from '../components/ConfirmDialog';
import { ReasonDialog } from '../components/ReasonDialog';
import { ConnectCommands } from '../components/ConnectCommands';
import { ConnectionCheck } from '../components/ConnectionCheck';
import { slugifyKey } from '../lib/apps';
import { EmptyState, Panel } from '../components/Panel';
import { StateBadge } from '../components/StateBadge';
import { agentAliasMaxLength, agentListLabel } from '../lib/agentAlias';
import { agentKeyTitle, defaultKeyLabel, keyPurposeForRelation } from '../lib/agentKeyLabel';
import { agentConnectionPaste } from '../lib/agentConnection';
import { projectRelation } from '../lib/agentRelation';
import { ApiError, apiFetch, publicApiOrigin } from '../lib/api';
import { formatWhen, shortId } from '../lib/format';
import { agentPresenceWords, isOnline, presenceWords } from '../lib/presence';
import type {
  AgentConnected,
  AgentCredential,
  AgentCredentialIssued,
  AgentGrant,
  AgentPrincipal,
  AgentStop,
  KeyTestResult,
  Lease,
  Membership,
  WhoAmI,
} from '../lib/types';
import { useActHere } from '../lib/useActHere';
import { whenWords } from '../lib/workStatus';
import { useWorkspace } from '../workspace/WorkspaceContext';

const CAPABILITIES: { value: string; label: string; help: string }[] = [
  { value: 'ReadKnowledge', label: 'Read knowledge', help: 'Read the plan outline, specifications and knowledge up to the ceiling.' },
  { value: 'WriteKnowledge', label: 'Write knowledge', help: 'Propose decisions, catalog changes and plan expansions (still needs human approval).' },
  { value: 'AssembleContext', label: 'Assemble context', help: 'Build revision-pinned context packages for tasks.' },
  { value: 'TraverseRelations', label: 'Traverse relations', help: 'Follow typed relations between knowledge items.' },
  { value: 'ExecuteWorkflow', label: 'Execute workflow', help: 'Take leases, submit change sets and request integration.' },
];
const PLANNING_CAPABILITIES = ['ReadKnowledge', 'WriteKnowledge', 'TraverseRelations'] as const;
const EXECUTION_CAPABILITIES = ['ReadKnowledge', 'AssembleContext', 'ExecuteWorkflow'] as const;
const AGENT_PRESETS = {
  Planning: PLANNING_CAPABILITIES as readonly string[],
  Execution: EXECUTION_CAPABILITIES as readonly string[],
  // Solo / pilot: one agent carries both roles. Use separate agents once several agents work in parallel.
  Combined: [...new Set<string>([...PLANNING_CAPABILITIES, ...EXECUTION_CAPABILITIES])] as readonly string[],
};
const CEILINGS = ['Public', 'Internal', 'Confidential', 'Restricted'] as const;

type AgentRecord = {
  agent: AgentPrincipal;
  credentials: AgentCredential[];
  grants: AgentGrant[];
  membership?: Membership;
};

type Confirmation = {
  title: string;
  body: ReactNode;
  confirmLabel: string;
  danger?: boolean;
  action: () => Promise<void>;
};

type Filter = 'all' | 'attention' | 'no-key' | 'offboarded';

function isPast(value?: string | null): boolean {
  return !!value && new Date(value).getTime() < Date.now();
}

/** Approved grants past their expiry are no longer effective, even though the stored status stays Approved. */
function grantState(grant: AgentGrant): string {
  return grant.status === 'Approved' && isPast(grant.expiresAt) ? 'Expired' : grant.status;
}

function credentialState(credential: AgentCredential): string {
  return credential.status === 'Active' && isPast(credential.expiresAt) ? 'Expired' : credential.status;
}

function endOfDayIso(date: string): string | null {
  return date ? new Date(`${date}T23:59:59`).toISOString() : null;
}

function capabilityLabel(value: string): string {
  return CAPABILITIES.find((item) => item.value === value)?.label ?? value;
}

function describeError(error: unknown): string {
  if (error instanceof ApiError) {
    try {
      const parsed = JSON.parse(error.body ?? '') as { message?: string; detail?: string; title?: string };
      return parsed.message ?? parsed.detail ?? parsed.title ?? error.message;
    } catch {
      return error.body || error.message;
    }
  }
  return error instanceof Error ? error.message : 'Request failed.';
}


function Stat({ label, value, hint, tone = 'neutral' }: { label: string; value: number | string; hint?: string; tone?: 'neutral' | 'warn' | 'ok' }) {
  const toneClass = tone === 'warn' ? 'text-amber-700' : tone === 'ok' ? 'text-emerald-700' : 'text-[var(--ink)]';
  return (
    <div className="panel rounded-2xl px-5 py-4">
      <p className="text-[11px] font-semibold uppercase tracking-[0.14em] text-[var(--muted)]">{label}</p>
      <p className={`font-display mt-2 text-3xl font-bold tabular-nums ${toneClass}`}>{value}</p>
      {hint ? <p className="mt-1 text-xs text-[var(--muted)]">{hint}</p> : null}
    </div>
  );
}

function Disclosure({ title, hint, children }: { title: string; hint?: string; children: ReactNode }) {
  return (
    <details className="group rounded-xl border border-[var(--line)] bg-white">
      <summary className="cursor-pointer list-none px-4 py-3 text-sm font-semibold text-[var(--ink)] [&::-webkit-details-marker]:hidden">
        <span className="mr-2 inline-block text-[var(--muted)] transition group-open:rotate-90" aria-hidden="true">›</span>
        {title}
        {hint ? <span className="ml-2 font-normal text-[var(--muted)]">{hint}</span> : null}
      </summary>
      <div className="space-y-3 border-t border-[var(--line)] px-4 py-4">{children}</div>
    </details>
  );
}

function AgentAliasForm({
  alias,
  disabled,
  onSave,
}: {
  alias: string;
  disabled: boolean;
  onSave: (alias: string) => void;
}) {
  const [draft, setDraft] = useState(alias);
  useEffect(() => {
    setDraft(alias);
  }, [alias]);

  function submit(event: FormEvent) {
    event.preventDefault();
    const name = draft.trim();
    if (!name) return;
    onSave(name);
  }

  return (
    <form onSubmit={submit} className="flex flex-wrap items-end gap-2">
      <label className="min-w-[12rem] flex-1 space-y-1">
        <span className="text-[11px] font-semibold uppercase tracking-[0.12em] text-[var(--muted)]">Name</span>
        <input
          id="agent-alias"
          className="field text-sm"
          maxLength={agentAliasMaxLength}
          value={draft}
          disabled={disabled}
          placeholder="Builder"
          onChange={(event) => setDraft(event.target.value)}
        />
      </label>
      <button type="submit" className="btn btn-primary text-xs" disabled={disabled || draft.trim().length === 0}>
        Save name
      </button>
      <p className="w-full text-xs text-[var(--muted)]">Shown on the agent list. Email stays the identity.</p>
    </form>
  );
}

export function AgentsPage() {
  const { managesWorkspace } = useWorkspace();
  if (managesWorkspace === false) {
    return (
      <Panel title="Agents">
        <EmptyState label="Owners and Admins of the workspace manage its agents. Ask one of them if an agent needs a key, a permission or a stop." />
      </Panel>
    );
  }
  return <ManageAgents />;
}

function ManageAgents() {
  const { principalId } = useAuth();
  const { tenantId, live, projects, project, setProjectId, members, runtimes, refresh } = useWorkspace();
  const [searchParams, setSearchParams] = useSearchParams();

  const [records, setRecords] = useState<AgentRecord[]>([]);
  const [leases, setLeases] = useState<Lease[]>([]);
  const [stops, setStops] = useState<AgentStop[]>([]);
  const [stopping, setStopping] = useState<AgentPrincipal | null>(null);
  const here = useActHere();
  const [selectedId, setSelectedId] = useState('');
  const [loading, setLoading] = useState(false);
  const [working, setWorking] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [note, setNote] = useState<string | null>(null);
  const [actorId, setActorId] = useState<string | undefined>(principalId);
  const [confirmation, setConfirmation] = useState<Confirmation | null>(null);
  const [issued, setIssued] = useState<AgentCredentialIssued | null>(null);
  const [copied, setCopied] = useState(false);
  const [testingKey, setTestingKey] = useState(false);
  const [keyTest, setKeyTest] = useState<KeyTestResult | null>(null);
  const secretRef = useRef<HTMLElement>(null);

  // The Issue key form sits far down the agent panel; bring the one-time secret into view when it appears.
  useEffect(() => {
    setKeyTest(null);
    if (issued) secretRef.current?.scrollIntoView({ behavior: 'smooth', block: 'center' });
  }, [issued]);

  const [search, setSearch] = useState('');
  const [filter, setFilter] = useState<Filter>('all');
  const [grantProjectFilter, setGrantProjectFilter] = useState('current');
  const [showDetails, setShowDetails] = useState(false);
  const [newEmail, setNewEmail] = useState('');
  const [keyForm, setKeyForm] = useState({ label: '', expires: '' });
  const [grantForm, setGrantForm] = useState({
    scope: 'project',
    capability: 'ReadKnowledge',
    ceiling: 'Internal',
    expires: '',
    approveNow: true,
  });

  const base = tenantId ? `/tenants/${tenantId}` : '';

  useEffect(() => {
    const requested = searchParams.get('projectId');
    if (!requested || projects.length === 0) return;
    if (!projects.some((item) => item.id === requested)) return;
    if (project?.id === requested) return;
    setProjectId(requested);
  }, [searchParams, projects, project?.id, setProjectId]);

  function onProjectChange(nextId: string) {
    setProjectId(nextId);
    const next = new URLSearchParams(searchParams);
    next.set('projectId', nextId);
    setSearchParams(next, { replace: true });
  }

  const loadAll = useCallback(async () => {
    if (!tenantId || !live) {
      setRecords([]);
      return;
    }
    setLoading(true);
    setError(null);
    try {
      const agents = await apiFetch<AgentPrincipal[]>(`${base}/agents`);
      const list = Array.isArray(agents) ? agents : [];
      const loaded = await Promise.all(
        list.map(async (agent) => {
          const [credentials, grants] = await Promise.all([
            apiFetch<AgentCredential[]>(`${base}/agents/${agent.id}/credentials`).catch(() => [] as AgentCredential[]),
            apiFetch<AgentGrant[]>(`${base}/agents/${agent.id}/grants`).catch(() => [] as AgentGrant[]),
          ]);
          return { agent, credentials, grants } satisfies AgentRecord;
        }),
      );
      setRecords(loaded);
      setSelectedId((current) => (current && loaded.some((r) => r.agent.id === current) ? current : loaded[0]?.agent.id ?? ''));

      if (project) {
        const [active, stopped] = await Promise.all([
          apiFetch<Lease[]>(`${base}/projects/${project.id}/coordination/leases`).catch(() => [] as Lease[]),
          apiFetch<AgentStop[]>(`${base}/projects/${project.id}/coordination/stops`).catch(() => [] as AgentStop[]),
        ]);
        setLeases(Array.isArray(active) ? active : []);
        setStops(Array.isArray(stopped) ? stopped : []);
      } else {
        setLeases([]);
        setStops([]);
      }
    } catch (err) {
      setError(describeError(err));
    } finally {
      setLoading(false);
    }
  }, [base, tenantId, live, project]);

  useEffect(() => {
    void loadAll();
  }, [loadAll]);

  useEffect(() => {
    if (principalId) {
      setActorId(principalId);
      return;
    }
    if (!live) return;
    apiFetch<WhoAmI>('/auth/whoami')
      .then((me) => setActorId(me.principalId ?? undefined))
      .catch(() => undefined);
  }, [principalId, live]);

  const enriched = useMemo(
    () =>
      records.map((record) => ({
        ...record,
        membership: members.find((member) => member.principalId === record.agent.id),
      })),
    [records, members],
  );

  const stats = useMemo(() => {
    const activeKeys = enriched.reduce((sum, r) => sum + r.credentials.filter((c) => credentialState(c) === 'Active').length, 0);
    const pending = enriched.reduce((sum, r) => sum + r.grants.filter((g) => g.status === 'Proposed').length, 0);
    // One that was stopped, or has no key any more, cannot do anything, however lately it was seen.
    const connected = enriched.filter((r) => !stops.some((stop) => stop.agentId === r.agent.id) &&
      r.credentials.some((c) => credentialState(c) === 'Active') &&
      runtimes.some((runtime) => runtime.principalId === r.agent.id && isOnline(runtime))).length;
    const activeAgents = enriched.filter((r) => r.agent.isActive && r.membership?.status !== 'Revoked').length;
    return { activeKeys, pending, connected, activeAgents };
  }, [enriched, runtimes, stops]);

  const pendingGrants = useMemo(
    () =>
      enriched.flatMap((record) =>
        record.grants.filter((grant) => grant.status === 'Proposed').map((grant) => ({ grant, agent: record.agent })),
      ),
    [enriched],
  );

  const related = useMemo(
    () =>
      enriched.flatMap((record) => {
        const relation = projectRelation(record.grants, project?.id);
        return relation ? [{ record, relation }] : [];
      }),
    [enriched, project?.id],
  );

  const shownRelated = useMemo(() => {
    if (!showDetails) return related;
    const term = search.trim().toLowerCase();
    return related.filter(({ record }) => {
      const haystack = `${agentListLabel(record.agent)} ${record.agent.email} ${record.agent.id}`.toLowerCase();
      if (term && !haystack.includes(term)) return false;
      const activeKeys = record.credentials.filter((c) => credentialState(c) === 'Active').length;
      const offboarded = !record.agent.isActive || record.membership?.status === 'Revoked';
      switch (filter) {
        case 'attention':
          return record.grants.some((g) => g.status === 'Proposed') || (!offboarded && activeKeys === 0);
        case 'no-key':
          return activeKeys === 0;
        case 'offboarded':
          return offboarded;
        default:
          return true;
      }
    });
  }, [related, showDetails, search, filter]);

  const selected = enriched.find((record) => record.agent.id === selectedId) ?? related[0]?.record ?? enriched[0];
  const selectedRelation = selected ? projectRelation(selected.grants, project?.id) : null;
  const selectedRuntimes = selected ? runtimes.filter((runtime) => runtime.principalId === selected.agent.id) : [];
  const selectedLeases = leases.filter((lease) => selectedRuntimes.some((runtime) => runtime.id === lease.runtimeId));

  async function act(action: () => Promise<void>, success?: string) {
    setWorking(true);
    setError(null);
    setNote(null);
    try {
      await action();
      if (success) setNote(success);
      await loadAll();
    } catch (err) {
      setError(describeError(err));
    } finally {
      setWorking(false);
    }
  }

  function requireActor(): string {
    if (!actorId) throw new Error('Could not resolve your Owner principal. Sign in again.');
    return actorId;
  }

  async function ensureMemberships(agentId: string) {
    const current = members.find((member) => member.principalId === agentId);
    if (!current) {
      const invited = await apiFetch<Membership>(`${base}/members`, {
        method: 'POST',
        body: JSON.stringify({ principalId: agentId, role: 'Member' }),
      });
      if (invited.status !== 'Active') await apiFetch(`${base}/members/${invited.id}/activate`, { method: 'POST' });
    } else if (current.status !== 'Active') {
      await apiFetch(`${base}/members/${current.id}/activate`, { method: 'POST' });
    }
    if (project) {
      await apiFetch(`${base}/projects/${project.id}/members`, {
        method: 'POST',
        body: JSON.stringify({ principalId: agentId, role: 'Member' }),
      }).catch(() => undefined); // already a project member
    }
  }

  /**
   * One click per role: connects an agent to the current application with that preset and issues its key. The agent's
   * address is generated, and an agent that already has it is reused, so there is nothing to type or to duplicate.
   */
  function connectPreset(preset: 'Planning' | 'Execution' | 'Combined') {
    if (!project) return;
    const email = `mcp-${slugifyKey(project.key) || 'app'}-${preset.toLowerCase()}@agents.devweave.local`;
    const existing = records.find((record) => record.agent.email.toLowerCase() === email);
    void act(async () => {
      const connected = await apiFetch<AgentConnected>(`${base}/agents/connect`, {
        method: 'POST',
        body: JSON.stringify({
          agentId: existing?.agent.id ?? null,
          newAgentEmail: existing ? null : email,
          projectId: project.id,
          preset,
        }),
      });
      setIssued(connected.credential);
      setCopied(false);
      setSelectedId(connected.agent.id);
    }, `${preset} agent connected to ${project.name}. Copy the connection now: it is shown only once.`);
  }

  function registerAgent(event: FormEvent) {
    event.preventDefault();
    const email = newEmail.trim();
    if (!email) return;
    void act(async () => {
      const agent = await apiFetch<AgentPrincipal>(`${base}/agents`, { method: 'POST', body: JSON.stringify({ email }) });
      await ensureMemberships(agent.id);
      await refresh();
      setNewEmail('');
      setSelectedId(agent.id);
    }, `Registered ${email}${project ? ` and added it to ${project.name}` : ''}. Grant capabilities and issue a key next.`);
  }

  function addToProject(agentId: string) {
    if (!project) return;
    void act(async () => {
      await ensureMemberships(agentId);
      await refresh();
    }, `Agent is a member of the tenant and ${project.name}.`);
  }

  function issueKey(event: FormEvent) {
    event.preventDefault();
    if (!selected) return;
    void act(async () => {
      const credential = await apiFetch<AgentCredentialIssued>(`${base}/agents/${selected.agent.id}/credentials`, {
        method: 'POST',
        body: JSON.stringify({
          label: keyForm.label.trim() || defaultKeyLabel(selected.agent, keyPurposeForRelation(selectedRelation)),
          expiresAt: endOfDayIso(keyForm.expires),
        }),
      });
      setIssued(credential);
      setCopied(false);
      setKeyForm({ label: '', expires: '' });
    }, 'API key issued. Copy the secret now: it is shown only once.');
  }

  function credentialAction(credential: AgentCredential, verb: 'disable' | 'enable') {
    if (!selected) return;
    void act(async () => {
      await apiFetch(`${base}/agents/${selected.agent.id}/credentials/${credential.id}/${verb}`, {
        method: 'POST',
        body: JSON.stringify({ actor: requireActor() }),
      });
    }, verb === 'disable'
      ? `Key “${agentKeyTitle(selected.agent, credential.label, selectedRelation)}” disabled. Enable it again at any time.`
      : `Key “${agentKeyTitle(selected.agent, credential.label, selectedRelation)}” enabled.`);
  }

  function confirmRotate(credential: AgentCredential) {
    if (!selected) return;
    const agentId = selected.agent.id;
    setConfirmation({
      title: 'Rotate API key?',
      body: <>The key <strong>{agentKeyTitle(selected.agent, credential.label, selectedRelation)}</strong> stops working immediately and a new secret is issued once. Update every runtime that uses it.</>,
      confirmLabel: 'Rotate key',
      action: async () => {
        const rotated = await apiFetch<AgentCredentialIssued>(`${base}/agents/${agentId}/credentials/${credential.id}/rotate`, {
          method: 'POST',
          body: JSON.stringify({ actor: requireActor(), expiresAt: credential.expiresAt ?? null }),
        });
        setIssued(rotated);
        setCopied(false);
      },
    });
  }

  function confirmRevokeKey(credential: AgentCredential) {
    if (!selected) return;
    const agentId = selected.agent.id;
    setConfirmation({
      title: 'Revoke API key?',
      body: <>Revoking <strong>{agentKeyTitle(selected.agent, credential.label, selectedRelation)}</strong> is permanent. Whatever uses it is refused from its next request. The agent’s other keys keep working, and work it has taken stays reserved until its time runs out.</>,
      confirmLabel: 'Revoke key',
      danger: true,
      action: async () => {
        await apiFetch(`${base}/agents/${agentId}/credentials/${credential.id}/revoke`, {
          method: 'POST',
          body: JSON.stringify({ actor: requireActor() }),
        });
        if (issued?.id === credential.id) setIssued(null);
      },
    });
  }

  function proposeGrant(event: FormEvent) {
    event.preventDefault();
    if (!selected) return;
    const projectId = grantForm.scope === 'tenant' ? null : grantForm.scope === 'project' ? project?.id ?? null : grantForm.scope;
    if (grantForm.scope === 'project' && !project) {
      setError('Select a project first, or choose tenant-wide scope.');
      return;
    }
    void act(async () => {
      if (projectId) await ensureMemberships(selected.agent.id);
      const grant = await apiFetch<AgentGrant>(`${base}/agent-grants`, {
        method: 'POST',
        body: JSON.stringify({
          agentId: selected.agent.id,
          projectId,
          capability: grantForm.capability,
          expiresAt: endOfDayIso(grantForm.expires),
          classificationCeiling: grantForm.ceiling,
        }),
      });
      if (grantForm.approveNow) {
        await apiFetch(`${base}/agent-grants/${grant.id}/approve`, {
          method: 'POST',
          body: JSON.stringify({ approver: requireActor() }),
        });
      }
    }, grantForm.approveNow
      ? `${capabilityLabel(grantForm.capability)} granted and approved.`
      : `${capabilityLabel(grantForm.capability)} proposed. It takes effect after approval.`);
  }

  function approveGrant(grant: AgentGrant) {
    void act(async () => {
      await apiFetch(`${base}/agent-grants/${grant.id}/approve`, {
        method: 'POST',
        body: JSON.stringify({ approver: requireActor() }),
      });
    }, `${capabilityLabel(grant.capability)} approved.`);
  }

  function applyPreset(preset: keyof typeof AGENT_PRESETS) {
    if (!selected || !project) {
      setError('Select a project before applying an agent preset.');
      return;
    }
    void act(async () => {
      await ensureMemberships(selected.agent.id);
      for (const capability of AGENT_PRESETS[preset]) {
        try {
          const grant = await apiFetch<AgentGrant>(`${base}/agent-grants`, {
            method: 'POST',
            body: JSON.stringify({
              agentId: selected.agent.id,
              projectId: project.id,
              capability,
              expiresAt: null,
              classificationCeiling: grantForm.ceiling,
            }),
          });
          await apiFetch(`${base}/agent-grants/${grant.id}/approve`, {
            method: 'POST',
            body: JSON.stringify({ approver: requireActor() }),
          });
        } catch {
          // Duplicate grants are fine when re-applying a preset.
        }
      }
    }, `${preset} preset applied (${AGENT_PRESETS[preset].join(', ')}).`);
  }

  function confirmRevokeGrant(grant: AgentGrant, email: string) {
    setConfirmation({
      title: grant.status === 'Proposed' ? 'Reject grant?' : 'Revoke grant?',
      body: <><strong>{capabilityLabel(grant.capability)}</strong> for {email} is removed. Revocation is permanent; propose a new grant to restore access.</>,
      confirmLabel: grant.status === 'Proposed' ? 'Reject' : 'Revoke grant',
      danger: true,
      action: async () => {
        await apiFetch(`${base}/agent-grants/${grant.id}/revoke`, {
          method: 'POST',
          body: JSON.stringify({ revoker: requireActor() }),
        });
      },
    });
  }

  const stopOf = (agentId: string) => stops.find((stop) => stop.agentId === agentId);

  /** One answer to "what is it doing", in the order that matters: stopped, no way in, then whether it is there. */
  function stateOf(record: AgentRecord): string {
    if (stopOf(record.agent.id)) return 'Stopped';
    if (!record.agent.isActive || record.membership?.status === 'Revoked') return 'Offboarded';
    if (!record.credentials.some((credential) => credentialState(credential) === 'Active')) return 'No working key';
    return agentPresenceWords(runtimes.filter((runtime) => runtime.principalId === record.agent.id));
  }

  async function stopAgent(agent: AgentPrincipal, reason: string) {
    if (!project) return;
    const done = await here.act('stop', () => apiFetch(`${base}/projects/${project.id}/coordination/stops`, {
      method: 'POST',
      body: JSON.stringify({ agentId: agent.id, reason }),
    }));
    if (done === undefined) return;
    setStopping(null);
    setNote(`${agentListLabel(agent)} is stopped in ${project.name}.`);
    await Promise.all([loadAll(), refresh()]);
  }

  function letWorkAgain(agent: AgentPrincipal) {
    const stop = stopOf(agent.id);
    if (!stop || !project) return;
    void act(async () => {
      await apiFetch(`${base}/projects/${project.id}/coordination/stops/${stop.id}/lift`, { method: 'POST' });
    }, `${agentListLabel(agent)} may work again.`);
  }

  function confirmRevokeRuntime(runtimeId: string) {
    if (!project) return;
    setConfirmation({
      title: 'Disconnect runtime?',
      body: 'The runtime is revoked for this project. It must register again before it can take work.',
      confirmLabel: 'Disconnect',
      danger: true,
      action: async () => {
        await apiFetch(`${base}/projects/${project.id}/coordination/runtimes/${runtimeId}/revoke`, { method: 'POST' });
        await refresh();
      },
    });
  }

  function saveAlias(agentId: string, alias: string) {
    const name = alias.trim();
    if (!name) return;
    void act(async () => {
      await apiFetch(`${base}/agents/${agentId}/alias`, {
        method: 'PUT',
        body: JSON.stringify({ alias: name }),
      });
    }, `Named this agent ${name}.`);
  }

  function confirmOffboard(record: AgentRecord & { membership?: Membership }) {
    const keys = record.credentials.filter((c) => c.status !== 'Revoked');
    const grants = record.grants.filter((g) => g.status !== 'Revoked');
    setConfirmation({
      title: `Offboard ${record.agent.email}?`,
      body: (
        <>
          This revokes <strong>{keys.length}</strong> API key(s), <strong>{grants.length}</strong> grant(s) and the tenant
          membership. History stays in the audit trail. This cannot be undone.
        </>
      ),
      confirmLabel: 'Offboard agent',
      danger: true,
      action: async () => {
        const actor = requireActor();
        for (const credential of keys) {
          await apiFetch(`${base}/agents/${record.agent.id}/credentials/${credential.id}/revoke`, {
            method: 'POST',
            body: JSON.stringify({ actor }),
          });
        }
        for (const grant of grants) {
          await apiFetch(`${base}/agent-grants/${grant.id}/revoke`, { method: 'POST', body: JSON.stringify({ revoker: actor }) });
        }
        if (record.membership && record.membership.status !== 'Revoked') {
          await apiFetch(`${base}/members/${record.membership.id}/revoke`, { method: 'POST' });
        }
        await refresh();
      },
    });
  }

  async function runConfirmation() {
    if (!confirmation) return;
    const current = confirmation;
    await act(current.action, `${current.confirmLabel}: done.`);
    setConfirmation(null);
  }

  const connectionPaste = issued && tenantId
    ? agentConnectionPaste({
        origin: publicApiOrigin(),
        tenantId,
        credentialId: issued.id,
        secret: issued.plainTextSecret,
        projectId: project?.id,
      })
    : '';

  async function testIssuedKey() {
    if (!tenantId || !issued) return;
    setTestingKey(true);
    setKeyTest(null);
    try {
      const result = await apiFetch<KeyTestResult>(`/tenants/${tenantId}/agent-credentials/${issued.id}/test`, {
        method: 'POST',
        body: JSON.stringify({ secret: issued.plainTextSecret, projectId: project?.id ?? null }),
      });
      setKeyTest(result);
    } catch (err) {
      setNote(describeError(err));
    } finally {
      setTestingKey(false);
    }
  }

  async function copyConnection() {
    if (!connectionPaste) return;
    try {
      await navigator.clipboard.writeText(connectionPaste);
      setCopied(true);
    } catch {
      setNote('Clipboard blocked: select the connection and copy it manually.');
    }
  }

  const issuedSecretPanel = issued ? (
    <section
      ref={secretRef}
      className="panel rounded-2xl border-amber-300 bg-amber-50/80 px-5 py-4"
      aria-live="polite"
    >
      <p className="text-xs font-semibold uppercase tracking-[0.14em] text-amber-900">Shown once. Give this to the desktop agent.</p>
      <p className="mt-2 text-sm text-amber-950">
        Key <span className="font-semibold">{issued.label}</span>. It contains the API key, the exchange address, and this application’s MCP address.
      </p>
      <pre className="mt-3 overflow-x-auto rounded-lg border border-amber-200 bg-white px-3 py-2 font-mono text-xs text-[var(--ink)]">
        {connectionPaste}
      </pre>
      <details className="mt-3">
        <summary className="cursor-pointer text-xs font-semibold uppercase tracking-[0.12em] text-amber-900">Separate commands</summary>
        <ConnectCommands
          exchangeUrl={`${publicApiOrigin()}/tenants/${tenantId}/agent-credentials/${issued.id}/authenticate`}
          secret={issued.plainTextSecret}
          mcpUrl={project ? `${publicApiOrigin()}/tenants/${tenantId}/projects/${project.id}/mcp/rpc` : undefined}
          onNote={setNote}
        />
      </details>
      <div className="mt-3 flex flex-wrap gap-2">
        <button type="button" className="btn btn-primary" onClick={() => void copyConnection()}>
          {copied ? 'Copied' : 'Copy connection'}
        </button>
        <button type="button" className="btn btn-ghost" disabled={testingKey || !live} onClick={() => void testIssuedKey()}>
          {testingKey ? 'Testing…' : 'Test this key'}
        </button>
        <button type="button" className="btn btn-ghost" onClick={() => setIssued(null)}>
          I have stored it
        </button>
      </div>
      {keyTest ? (
        <div className="mt-3 rounded-lg border border-amber-200 bg-white px-3 py-2" role="status">
          <p className="text-xs font-semibold text-[var(--ink)]">
            {keyTest.ok ? 'Key works end to end.' : 'Key test failed.'}
          </p>
          <ul className="mt-1 space-y-1 text-xs">
            {keyTest.stages.map((stage) => (
              <li key={stage.name}>
                <span className="font-mono">
                  {stage.status === 'passed' ? '✓' : stage.status === 'failed' ? '✗' : '–'} {stage.name}
                </span>{' '}
                <span className="text-[var(--muted)]">{stage.detail}</span>
              </li>
            ))}
          </ul>
        </div>
      ) : null}
    </section>
  ) : null;

  const projectName = (id?: string | null) => (id ? projects.find((p) => p.id === id)?.name ?? shortId(id) : 'All projects');
  const disabled = !live || working;

  return (
    <div className="space-y-6">
      <section className="panel rounded-2xl px-6 py-6">
        <div className="flex flex-wrap items-start justify-between gap-4">
          <div>
            <p className="text-[11px] font-semibold uppercase tracking-[0.18em] text-[var(--signal)]">
              <Link to="/apps" className="hover:underline">Applications</Link>
              {' · '}
              Agents
            </p>
            <h2 className="font-display mt-2 text-3xl font-bold tracking-tight">
              {project ? project.name : 'Choose an application'}
            </h2>
            <div className="mt-4 flex flex-wrap items-center gap-3">
              <label className="sr-only" htmlFor="agents-project">Application</label>
              <select
                id="agents-project"
                className="field max-w-xs"
                value={project?.id ?? ''}
                onChange={(event) => onProjectChange(event.target.value)}
                disabled={!live || projects.length === 0}
              >
                {projects.map((item) => (
                  <option key={item.id} value={item.id}>{item.name}</option>
                ))}
              </select>
              <Link to="/apps" className="text-sm font-semibold text-[var(--signal)] hover:underline">
                All applications
              </Link>
            </div>
          </div>
          <button type="button" className="btn btn-ghost" onClick={() => void loadAll()} disabled={!live || loading}>
            {loading ? 'Refreshing…' : 'Refresh'}
          </button>
        </div>
        {!live ? (
          <p className="mt-4 text-sm text-amber-800">Sign in as a tenant Owner to manage agents.</p>
        ) : null}
        {error ? (
          <div role="alert" className="mt-4 rounded-xl border border-rose-200 bg-rose-50 px-4 py-3 text-sm text-rose-800">{error}</div>
        ) : null}
        {note ? <p className="mt-4 text-sm text-[var(--ink)]" role="status">{note}</p> : null}
      </section>

      <section className="panel rounded-2xl px-5 py-5">
        <h3 className="font-display text-lg font-bold">Connect an agent</h3>
        <p className="mt-1 max-w-2xl text-sm text-[var(--muted)]">
          One click creates the agent, approves its access{project ? ` to ${project.name}` : ''}, and shows a key once.
        </p>
        <div className="mt-4 grid gap-3 md:grid-cols-3">
          {([
            ['Planning', 'Planning', 'Designs the plan from your requirements.'],
            ['Execution', 'Execution', 'Takes ready work and builds it.'],
            ['Combined', 'Solo', 'Does both. Use this for one agent.'],
          ] as const).map(([preset, label, hint]) => (
            <button
              key={preset}
              type="button"
              className="rounded-xl border border-[var(--line)] bg-white px-4 py-3 text-left transition hover:border-[var(--signal)] disabled:opacity-50"
              disabled={disabled || !project}
              onClick={() => connectPreset(preset)}
            >
              <span className="block text-sm font-semibold text-[var(--ink)]">{label}</span>
              <span className="mt-1 block text-xs font-normal text-[var(--muted)]">{hint}</span>
            </button>
          ))}
        </div>
        {!project ? <p className="mt-3 text-sm text-amber-800">Create or select an application first.</p> : null}
        <details className="mt-4">
          <summary className="cursor-pointer text-sm font-semibold text-[var(--muted)]">Use a specific email instead</summary>
          <form onSubmit={registerAgent} className="mt-3 flex gap-2">
            <label className="sr-only" htmlFor="new-agent-email">Agent email</label>
            <input
              id="new-agent-email"
              type="email"
              className="field font-mono text-sm"
              placeholder="builder@agents.example.com"
              value={newEmail}
              disabled={disabled}
              onChange={(event) => setNewEmail(event.target.value)}
              required
            />
            <button type="submit" className="btn btn-primary shrink-0" disabled={disabled || !newEmail.trim()}>
              Add
            </button>
          </form>
          <p className="mt-2 text-xs text-[var(--muted)]">This only registers the agent. Grant access and issue a key afterwards.</p>
        </details>
      </section>

      <Disclosure title="Activity" hint={`${stats.activeAgents} agents · ${stats.activeKeys} keys · ${stats.connected} online`}>
        <div className="grid grid-cols-2 gap-4 lg:grid-cols-4">
          <Stat label="Agents" value={stats.activeAgents} hint={`${enriched.length} registered`} />
          <Stat label="Active API keys" value={stats.activeKeys} />
          <Stat label="Awaiting approval" value={stats.pending} tone={stats.pending > 0 ? 'warn' : 'neutral'} hint="Proposed grants" />
          <Stat
            label="Agents online"
            value={stats.connected}
            tone={stats.connected > 0 ? 'ok' : 'neutral'}
            hint={project ? `in ${project.name} · ${leases.length} active lease(s)` : 'select a project'}
          />
        </div>
      </Disclosure>

      {/* The secret normally shows inside the key list it belongs to; fall back to the top of the page
          when a different agent is selected so it can never be missed. */}
      {issued ? issuedSecretPanel : null}

      {pendingGrants.length > 0 ? (
        <Panel title="Needs your approval" subtitle="Proposed grants have no effect until a tenant Owner approves them.">
          <ul className="divide-y divide-[var(--line)]">
            {pendingGrants.map(({ grant, agent }) => (
              <li key={grant.id} className="flex flex-wrap items-center justify-between gap-3 px-5 py-3">
                <div className="min-w-0">
                  <p className="text-sm font-semibold text-[var(--ink)]">
                    {capabilityLabel(grant.capability)} <span className="font-normal text-[var(--muted)]">for</span> {agent.email}
                  </p>
                  <p className="mt-0.5 text-xs text-[var(--muted)]">
                    {projectName(grant.projectId)} · up to {grant.classificationCeiling} · proposed {formatWhen(grant.grantedAt)}
                    {grant.expiresAt ? ` · expires ${formatWhen(grant.expiresAt)}` : ''}
                  </p>
                </div>
                <div className="flex gap-2">
                  <button type="button" className="btn btn-primary px-3 py-1.5 text-xs" disabled={disabled} onClick={() => approveGrant(grant)}>
                    Approve
                  </button>
                  <button type="button" className="btn btn-ghost px-3 py-1.5 text-xs" disabled={disabled} onClick={() => confirmRevokeGrant(grant, agent.email)}>
                    Reject
                  </button>
                </div>
              </li>
            ))}
          </ul>
        </Panel>
      ) : null}

      <div className={`grid gap-6 ${showDetails ? 'xl:grid-cols-[minmax(0,22rem)_minmax(0,1fr)]' : ''}`}>
        <Panel
          title="Agents on this application"
          subtitle={project ? project.name : 'Choose an application'}
          actions={
            <button type="button" className="btn btn-ghost text-xs" onClick={() => setShowDetails((open) => !open)}>
              {showDetails ? 'Hide details' : 'Details'}
            </button>
          }
        >
          {showDetails ? (
          <details className="border-b border-[var(--line)]">
            <summary className="cursor-pointer px-5 py-3 text-sm font-semibold text-[var(--muted)]">Search and filter</summary>
            <div className="space-y-2 px-5 pb-4">
              <input
                aria-label="Search agents"
                className="field text-sm"
                placeholder="Search by name, email, or id"
                value={search}
                onChange={(event) => setSearch(event.target.value)}
              />
              <div className="flex flex-wrap gap-1.5" role="group" aria-label="Filter agents">
                {([
                  ['all', 'All'],
                  ['attention', 'Needs attention'],
                  ['no-key', 'No active key'],
                  ['offboarded', 'Offboarded'],
                ] as const).map(([value, label]) => (
                  <button
                    key={value}
                    type="button"
                    aria-pressed={filter === value}
                    onClick={() => setFilter(value)}
                    className={`rounded-full px-3 py-1 text-xs font-semibold transition ${
                      filter === value ? 'bg-[var(--ink)] text-white' : 'bg-slate-100 text-[var(--muted)] hover:text-[var(--ink)]'
                    }`}
                  >
                    {label}
                  </button>
                ))}
              </div>
            </div>
          </details>
          ) : null}

          {shownRelated.length === 0 ? (
            <EmptyState label={related.length === 0 ? 'No agents on this application yet.' : 'No agents match this filter.'} />
          ) : (
            <ul className="divide-y divide-[var(--line)]">
              {shownRelated.map(({ record, relation }) => {
                const active = record.agent.id === selected?.agent.id;
                const stop = stopOf(record.agent.id);
                return (
                  <li key={record.agent.id} className={`px-5 py-3 ${active && showDetails ? 'bg-teal-50/70' : ''}`}>
                    <div className="flex flex-wrap items-center justify-between gap-3">
                      <button
                        type="button"
                        onClick={() => {
                          setSelectedId(record.agent.id);
                          setShowDetails(true);
                        }}
                        aria-current={active && showDetails ? 'true' : undefined}
                        className="min-w-0 text-left hover:underline"
                      >
                        <span className="block truncate text-sm font-semibold text-[var(--ink)]">{agentListLabel(record.agent)}</span>
                        <span className={`mt-0.5 block text-xs ${stop ? 'font-semibold text-rose-800' : 'text-[var(--muted)]'}`}>{relation} · {stateOf(record)}</span>
                      </button>
                      {stop ? (
                        <button type="button" className="btn btn-primary shrink-0 px-3 py-1 text-xs" disabled={disabled} onClick={() => letWorkAgain(record.agent)}>Let it work again</button>
                      ) : (
                        <button type="button" className="btn btn-ghost shrink-0 px-3 py-1 text-xs text-rose-700" disabled={disabled} onClick={() => setStopping(record.agent)} aria-label={`Stop ${agentListLabel(record.agent)}`}>Stop</button>
                      )}
                    </div>
                    {stop ? <p className="mt-1 break-words text-xs text-[var(--muted)]">{stop.reason} Stopped {whenWords(stop.stoppedAt)}.</p> : null}
                  </li>
                );
              })}
            </ul>
          )}
        </Panel>

        {showDetails ? !selected ? (
          <Panel title="Agent details">
            <EmptyState label="Register an agent to manage its access." />
          </Panel>
        ) : (
          <section className="panel overflow-hidden rounded-2xl">
            <header className="border-b border-[var(--line)] px-5 py-4">
              <h2 className="font-display truncate text-xl font-bold tracking-tight">
                {selectedRelation ?? selected.agent.email}
              </h2>
              {selectedRelation ? <p className="mt-1 truncate text-sm text-[var(--muted)]">{selected.agent.email}</p> : null}
              <p className="mt-1 text-sm text-[var(--muted)]">
                {stopOf(selected.agent.id)
                  ? 'Stopped in this application. It is refused until you let it work again.'
                  : selectedRuntimes.some((runtime) => isOnline(runtime)) && selected.credentials.some((credential) => credentialState(credential) === 'Active')
                  ? 'Online in this application.'
                  : !selected.agent.isActive || selected.membership?.status === 'Revoked'
                    ? 'This agent is offboarded.'
                    : selected.credentials.some((credential) => credentialState(credential) === 'Active')
                      && selected.grants.some((grant) => grantState(grant) === 'Approved')
                      ? 'Ready to connect. The key is shown once, just after you connect.'
                      : selected.credentials.some((credential) => credentialState(credential) === 'Active')
                        ? 'This agent has a key and still needs approved access.'
                        : 'No active key. Connect this role again to issue one.'}
              </p>
              <div className="mt-4">
                <AgentAliasForm
                  key={selected.agent.id}
                  alias={selected.agent.alias ?? ''}
                  disabled={disabled}
                  onSave={(alias) => saveAlias(selected.agent.id, alias)}
                />
              </div>
            </header>

            <div className="space-y-4 px-5 py-5">
              <ConnectionCheck
                tenantId={tenantId}
                agentId={selected.agent.id}
                projectId={project?.id}
                projectName={project?.name}
                live={live}
              />
              <Disclosure
                title="Access grants"
                hint={`${selected.grants.filter((grant) => grantState(grant) === 'Approved').length} approved`}
              >
                {selected.grants.length === 0 ? (
                  <p className="text-sm text-[var(--muted)]">No grants. The agent can authenticate but cannot read or do anything.</p>
                ) : (
                  <>
                <label className="flex flex-wrap items-center gap-2 text-sm">
                  <span className="text-[11px] font-semibold uppercase tracking-[0.12em] text-[var(--muted)]">Application</span>
                  <select
                    className="field max-w-xs text-sm"
                    aria-label="Filter grants by application"
                    value={grantProjectFilter}
                    onChange={(event) => setGrantProjectFilter(event.target.value)}
                  >
                    <option value="current">{project ? project.name : 'This application'}</option>
                    <option value="all">All applications</option>
                    {projects
                      .filter((item) => item.id !== project?.id)
                      .map((item) => (
                        <option key={item.id} value={item.id}>{item.name}</option>
                      ))}
                  </select>
                </label>
                {(() => {
                  const scopeId = grantProjectFilter === 'current' ? project?.id : grantProjectFilter === 'all' ? undefined : grantProjectFilter;
                  const shown = scopeId
                    ? selected.grants.filter((grant) => !grant.projectId || grant.projectId === scopeId)
                    : selected.grants;
                  if (shown.length === 0) {
                    return <p className="text-sm text-[var(--muted)]">No grants for this application.</p>;
                  }
                  return (
                  <ul className="divide-y divide-[var(--line)] rounded-xl border border-[var(--line)]">
                    {shown.map((grant) => {
                      const state = grantState(grant);
                      return (
                        <li key={grant.id} className={`flex flex-wrap items-center justify-between gap-3 px-4 py-3 text-sm ${state === 'Revoked' ? 'text-[var(--muted)]' : ''}`}>
                          <div className="min-w-0">
                            <p className="font-semibold">{capabilityLabel(grant.capability)}</p>
                            <p className="mt-0.5 break-words text-xs text-[var(--muted)]">
                              {projectName(grant.projectId)}, up to {grant.classificationCeiling}{grant.expiresAt ? `, ends ${formatWhen(grant.expiresAt)}` : ', never ends'}
                            </p>
                          </div>
                          <div className="flex flex-wrap items-center gap-1.5">
                            <StateBadge value={state} />
                            <div className="flex justify-end gap-1.5">
                              {grant.status === 'Proposed' ? (
                                <button type="button" className="btn btn-primary px-2 py-1 text-xs" disabled={disabled} onClick={() => approveGrant(grant)}>
                                  Approve
                                </button>
                              ) : null}
                              {grant.status !== 'Revoked' ? (
                                <button
                                  type="button"
                                  className="btn btn-ghost px-2 py-1 text-xs"
                                  disabled={disabled}
                                  onClick={() => confirmRevokeGrant(grant, selected.agent.email)}
                                >
                                  {grant.status === 'Proposed' ? 'Reject' : 'Revoke'}
                                </button>
                              ) : null}
                            </div>
                          </div>
                        </li>
                      );
                    })}
                  </ul>
                  );
                })()}
                  </>
                )}

                <div className="flex flex-wrap gap-2 rounded-xl border border-[var(--line)] bg-[var(--mist)]/40 px-4 py-3">
                  <p className="w-full text-[11px] font-semibold uppercase tracking-[0.12em] text-[var(--muted)]">
                    Role presets
                  </p>
                  <button type="button" className="btn btn-ghost text-xs" disabled={disabled || !project} onClick={() => applyPreset('Planning')}>
                    Apply Planning
                  </button>
                  <button type="button" className="btn btn-ghost text-xs" disabled={disabled || !project} onClick={() => applyPreset('Execution')}>
                    Apply Execution
                  </button>
                  <button type="button" className="btn btn-ghost text-xs" disabled={disabled || !project} onClick={() => applyPreset('Combined')}>
                    Apply Planning + Execution
                  </button>
                  <p className="w-full text-xs text-[var(--muted)]">
                    Planning: design and propose_initial_plan. Execution: leases and change sets. Planning + Execution
                    gives one agent both roles, fine for a solo or pilot agent; use separate agents when several agents
                    work in parallel.
                  </p>
                </div>

                <form onSubmit={proposeGrant} className="grid gap-3 rounded-xl border border-dashed border-[var(--line)] p-4 sm:grid-cols-2 lg:grid-cols-4">
                  <label className="space-y-1">
                    <span className="text-[11px] font-semibold uppercase tracking-[0.12em] text-[var(--muted)]">Capability</span>
                    <select
                      className="field text-sm"
                      value={grantForm.capability}
                      disabled={disabled}
                      onChange={(event) => setGrantForm((f) => ({ ...f, capability: event.target.value }))}
                    >
                      {CAPABILITIES.map((item) => (
                        <option key={item.value} value={item.value}>{item.label}</option>
                      ))}
                    </select>
                  </label>
                  <label className="space-y-1">
                    <span className="text-[11px] font-semibold uppercase tracking-[0.12em] text-[var(--muted)]">Scope</span>
                    <select
                      className="field text-sm"
                      value={grantForm.scope}
                      disabled={disabled}
                      onChange={(event) => setGrantForm((f) => ({ ...f, scope: event.target.value }))}
                    >
                      <option value="project">Current project{project ? ` (${project.name})` : ''}</option>
                      {projects
                        .filter((item) => item.id !== project?.id)
                        .map((item) => (
                          <option key={item.id} value={item.id}>{item.name}</option>
                        ))}
                      <option value="tenant">All projects (tenant-wide)</option>
                    </select>
                  </label>
                  <label className="space-y-1">
                    <span className="text-[11px] font-semibold uppercase tracking-[0.12em] text-[var(--muted)]" title="Highest knowledge classification the agent can see">Ceiling</span>
                    <select
                      className="field text-sm"
                      value={grantForm.ceiling}
                      disabled={disabled}
                      onChange={(event) => setGrantForm((f) => ({ ...f, ceiling: event.target.value }))}
                    >
                      {CEILINGS.map((value) => (
                        <option key={value} value={value}>{value}</option>
                      ))}
                    </select>
                  </label>
                  <label className="space-y-1">
                    <span className="text-[11px] font-semibold uppercase tracking-[0.12em] text-[var(--muted)]">Expires (optional)</span>
                    <input
                      type="date"
                      className="field text-sm"
                      value={grantForm.expires}
                      disabled={disabled}
                      onChange={(event) => setGrantForm((f) => ({ ...f, expires: event.target.value }))}
                    />
                  </label>
                  <p className="text-xs leading-relaxed text-[var(--muted)] sm:col-span-2 lg:col-span-4">
                    {CAPABILITIES.find((item) => item.value === grantForm.capability)?.help}
                  </p>
                  <div className="flex flex-wrap items-center justify-between gap-3 sm:col-span-2 lg:col-span-4">
                    <label className="flex items-center gap-2 text-sm">
                      <input
                        type="checkbox"
                        checked={grantForm.approveNow}
                        disabled={disabled}
                        onChange={(event) => setGrantForm((f) => ({ ...f, approveNow: event.target.checked }))}
                      />
                      Approve now (I am the reviewing Owner)
                    </label>
                    <button type="submit" className="btn btn-primary" disabled={disabled}>
                      {grantForm.approveNow ? 'Grant access' : 'Propose grant'}
                    </button>
                  </div>
                </form>
              </Disclosure>

              <Disclosure
                title={`API keys for ${agentListLabel(selected.agent)}`}
                hint={`${selected.credentials.filter((credential) => credentialState(credential) === 'Active').length} active`}
              >
                {selected.credentials.length === 0 ? (
                  <p className="text-sm text-[var(--muted)]">No keys. Issue one so a runtime can exchange it for a bearer token.</p>
                ) : (
                  <ul className="divide-y divide-[var(--line)] rounded-xl border border-[var(--line)]">
                    {[...selected.credentials]
                      .sort((a, b) => b.createdAt.localeCompare(a.createdAt))
                      .map((credential) => {
                        const state = credentialState(credential);
                        return (
                          <li key={credential.id} className={`flex flex-wrap items-center justify-between gap-3 px-4 py-3 text-sm ${state === 'Revoked' ? 'text-[var(--muted)]' : ''}`}>
                            <div className="min-w-0">
                              <p className={`break-words font-semibold ${state === 'Revoked' ? 'line-through' : 'text-[var(--ink)]'}`}>
                                {agentKeyTitle(selected.agent, credential.label, selectedRelation)}
                              </p>
                              <p className="mt-0.5 text-xs text-[var(--muted)]">
                                Created {formatWhen(credential.createdAt)}
                                {credential.revokedAt ? `, revoked ${formatWhen(credential.revokedAt)}` : credential.expiresAt ? `, ends ${formatWhen(credential.expiresAt)}` : ', never ends'}
                              </p>
                            </div>
                            <div className="flex flex-wrap items-center gap-1.5">
                              <StateBadge value={state} />
                          <div className="flex flex-wrap justify-end gap-1.5">
                            {credential.status === 'Active' ? (
                              <button type="button" className="btn btn-ghost px-2 py-1 text-xs" disabled={disabled} onClick={() => credentialAction(credential, 'disable')}>
                                Disable
                              </button>
                            ) : null}
                            {credential.status === 'Disabled' ? (
                              <button type="button" className="btn btn-ghost px-2 py-1 text-xs" disabled={disabled} onClick={() => credentialAction(credential, 'enable')}>
                                Enable
                              </button>
                            ) : null}
                            {credential.status !== 'Revoked' ? (
                              <>
                                <button type="button" className="btn btn-ghost px-2 py-1 text-xs" disabled={disabled} onClick={() => confirmRotate(credential)}>
                                  Rotate
                                </button>
                                <button type="button" className="btn btn-ghost px-2 py-1 text-xs text-rose-700" disabled={disabled} onClick={() => confirmRevokeKey(credential)}>
                                  Revoke
                                </button>
                              </>
                            ) : null}
                          </div>
                            </div>
                          </li>
                        );
                      })}
                  </ul>
                )}
                <form onSubmit={issueKey} className="flex flex-wrap items-end gap-3 rounded-xl border border-dashed border-[var(--line)] p-4">
                  <label className="min-w-[12rem] flex-1 space-y-1">
                    <span className="text-[11px] font-semibold uppercase tracking-[0.12em] text-[var(--muted)]">Key label</span>
                    <input
                      className="field text-sm"
                      value={keyForm.label}
                      placeholder={agentKeyTitle(selected.agent, defaultKeyLabel(selected.agent, keyPurposeForRelation(selectedRelation)), selectedRelation)}
                      disabled={disabled}
                      onChange={(event) => setKeyForm((f) => ({ ...f, label: event.target.value }))}
                    />
                    <span className="block text-xs text-[var(--muted)]">
                      Leave blank to name it {agentKeyTitle(selected.agent, defaultKeyLabel(selected.agent, keyPurposeForRelation(selectedRelation)), selectedRelation)}.
                    </span>
                  </label>
                  <label className="space-y-1">
                    <span className="text-[11px] font-semibold uppercase tracking-[0.12em] text-[var(--muted)]">Expires (optional)</span>
                    <input
                      type="date"
                      className="field text-sm"
                      value={keyForm.expires}
                      disabled={disabled}
                      onChange={(event) => setKeyForm((f) => ({ ...f, expires: event.target.value }))}
                    />
                  </label>
                  <button type="submit" className="btn btn-primary" disabled={disabled}>
                    Issue key
                  </button>
                </form>
              </Disclosure>

              <Disclosure
                title="Runtimes"
                hint={selectedRuntimes.length === 0 ? 'none yet' : `${selectedRuntimes.filter((runtime) => isOnline(runtime)).length} online`}
              >
                {selectedRuntimes.length === 0 ? (
                  <p className="text-sm text-[var(--muted)]">
                    No runtime registered in this project. A runtime appears after the agent calls <code className="font-mono text-xs">register_runtime</code>.
                  </p>
                ) : (
                  <ul className="divide-y divide-[var(--line)] rounded-xl border border-[var(--line)]">
                    {selectedRuntimes.map((runtime) => {
                      const held = selectedLeases.filter((lease) => lease.runtimeId === runtime.id);
                      return (
                        <li key={runtime.id} className="px-4 py-3">
                          <div className="flex flex-wrap items-center justify-between gap-3">
                            <div>
                              <p className="text-sm font-semibold">{runtime.runtimeClass}</p>
                              <p className="mt-0.5 font-mono text-[11px] text-[var(--muted)]">
                                {shortId(runtime.id)}
                              </p>
                            </div>
                            <div className="flex items-center gap-1.5">
                              <span className="text-xs text-[var(--muted)]">{presenceWords(runtime)}</span>
                              {runtime.status === 'Connected' ? (
                                <button type="button" className="btn btn-ghost px-2 py-1 text-xs" disabled={disabled} onClick={() => confirmRevokeRuntime(runtime.id)}>
                                  Disconnect
                                </button>
                              ) : null}
                            </div>
                          </div>
                          {held.length > 0 ? (
                            <ul className="mt-2 space-y-1">
                              {held.map((lease) => (
                                <li key={lease.id} className="rounded-lg bg-slate-50 px-3 py-1.5 font-mono text-[11px] text-[var(--muted)]">
                                  holds {lease.resourceScope} until {formatWhen(lease.expiresAt)}
                                </li>
                              ))}
                            </ul>
                          ) : null}
                        </li>
                      );
                    })}
                  </ul>
                )}
              </Disclosure>

              <Disclosure title="How this agent calls DevWeave">
                <p className="text-sm text-[var(--muted)]">
                  The connection copied when a key is issued contains the secret, the exchange address, and this application’s MCP address.
                </p>
                <pre className="overflow-x-auto rounded-xl border border-[var(--line)] bg-white px-3 py-3 font-mono text-[11px] leading-relaxed text-[var(--ink)]">
{`POST ${publicApiOrigin()}/tenants/${tenantId ?? '{tenantId}'}/projects/${project?.id ?? '{projectId}'}/mcp/rpc`}
                </pre>
              </Disclosure>

              <Disclosure title="Manage this agent" hint={shortId(selected.agent.id)}>
                <div className="flex flex-wrap gap-1.5">
                  <StateBadge label="principal" value={selected.agent.isActive ? 'Active' : 'Inactive'} />
                  <StateBadge label="tenant" value={selected.membership?.status ?? 'Not a member'} />
                  {selected.membership ? <StateBadge label="role" value={selected.membership.role} /> : null}
                </div>
                <p className="font-mono text-[11px] text-[var(--muted)]">{selected.agent.id}</p>
                <p className="text-sm text-[var(--muted)]">{selected.agent.email}</p>
                <div className="flex flex-wrap gap-2">
                  {project ? (
                    <button type="button" className="btn btn-ghost text-xs" disabled={disabled} onClick={() => addToProject(selected.agent.id)}>
                      Add to {project.name}
                    </button>
                  ) : null}
                  <button type="button" className="btn btn-danger text-xs" disabled={disabled} onClick={() => confirmOffboard(selected)}>
                    Offboard
                  </button>
                </div>
              </Disclosure>
            </div>
          </section>
        ) : null}
      </div>

      <ReasonDialog
        open={stopping !== null}
        title={`Stop ${stopping ? agentListLabel(stopping) : 'this agent'}?`}
        body={<p>It is refused at its next request, in {project?.name ?? 'this application'} only. The work it holds is free for other agents at once. What it recorded stays. You can let it work again at any time.</p>}
        placeholder="For example: it keeps changing the wrong files"
        confirmLabel="Stop agent"
        danger
        busy={here.busy}
        refused={here.refused('stop')}
        onCancel={() => setStopping(null)}
        onConfirm={(reason) => stopping && void stopAgent(stopping, reason)}
      />

      <ConfirmDialog
        open={confirmation !== null}
        title={confirmation?.title ?? ''}
        body={confirmation?.body}
        confirmLabel={confirmation?.confirmLabel}
        danger={confirmation?.danger}
        busy={working}
        onConfirm={() => void runConfirmation()}
        onCancel={() => setConfirmation(null)}
      />
    </div>
  );
}
