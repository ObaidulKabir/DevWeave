import { FormEvent, ReactNode, useCallback, useEffect, useState } from 'react';
import { Link } from 'react-router-dom';
import { ConfirmDialog } from '../components/ConfirmDialog';
import { ReasonDialog } from '../components/ReasonDialog';
import { EmptyState, Panel, Row } from '../components/Panel';
import { StateBadge } from '../components/StateBadge';
import { apiFetch } from '../lib/api';
import { formatWhen, shortId } from '../lib/format';
import { campaignsStillOnOlderPlan, versionName } from '../lib/plan';
import type {
  Campaign,
  CodebaseTarget,
  CoordinationChannel,
  CoordinationMessage,
  PlanBaselineSummary,
  PlanStatus,
} from '../lib/types';
import {
  asChannelList,
  asMessageList,
  messagePayloadText,
  prettyCoordinationPayload,
  summarizeCoordinationPayload,
} from '../lib/coordination';
import { useActHere } from '../lib/useActHere';
import { useWorkspace } from '../workspace/WorkspaceContext';

/** How it runs, and the commit it started from. Source control says more about that commit. */
function campaignSubtitle(campaign: Campaign): ReactNode {
  const pins = campaign.pins ?? [];
  if (pins.length === 0) return campaign.executionMode;
  return (
    <>
      {campaign.executionMode} ·{' '}
      <Link className="font-semibold text-[var(--signal)] hover:underline" to="/source-control#pins">
        {pins.map((pin) => `${pin.repositoryId}@${pin.baseCommitSha.slice(0, 7)}`).join(', ')}
      </Link>
    </>
  );
}

/** One campaign, with stopping it and starting it again. A campaign on an older plan never starts again as it was. */
function CampaignRow({ campaign, onCurrentPlan, base, onChanged }: {
  campaign: Campaign;
  /** Undefined until it is known. Nothing is offered that depends on it before that. */
  onCurrentPlan?: boolean;
  base?: string;
  onChanged: () => Promise<void>;
}) {
  const { live, project } = useWorkspace();
  const { act, busy, refused } = useActHere();
  const [asking, setAsking] = useState(false);
  const running = campaign.status === 'Active' || campaign.status === 'Proposed';
  const stopped = campaign.status === 'Suspended';

  async function move(targetState: 'Active' | 'Suspended', reason: string) {
    const moved = await act('move', () => apiFetch(`${base}/campaigns/${campaign.id}/transition`, {
      method: 'POST',
      body: JSON.stringify({ targetState, reason, expectedVersion: 1, idempotencyKey: crypto.randomUUID() }),
    }));
    if (moved === undefined) return;
    setAsking(false);
    await onChanged();
  }

  return (
    <div className="px-5 py-4">
      <div className="flex flex-wrap items-start justify-between gap-3">
        <div className="min-w-0">
          <p className="break-words text-sm font-semibold">{campaign.objective}</p>
          <p className="mt-1 break-words text-xs text-[var(--muted)]">{campaignSubtitle(campaign)}</p>
        </div>
        <div className="flex shrink-0 items-center gap-2">
          <StateBadge value={campaign.status} />
          {project?.mayManage === false ? null : running ? (
            <button type="button" className="btn btn-ghost px-3 py-1 text-xs" disabled={!live || busy} onClick={() => setAsking(true)}>Stop</button>
          ) : stopped && onCurrentPlan ? (
            <button type="button" className="btn btn-ghost px-3 py-1 text-xs" disabled={!live || busy} onClick={() => void move('Active', '')}>Start again</button>
          ) : null}
        </div>
      </div>
      {stopped && onCurrentPlan === false ? (
        <p className="mt-2 text-xs text-amber-900">
          A newer plan replaced the one it was built on. <Link className="font-semibold underline" to="/plan-versions">Decide what happens to its work</Link>
        </p>
      ) : null}
      {asking ? null : refused('move')}
      <ReasonDialog
        open={asking}
        title="Stop this campaign?"
        body={<p>Agents can no longer take its work, record commits for it or ask to integrate it. You can start it again later.</p>}
        placeholder="For example: the payment rules are changing"
        confirmLabel="Stop campaign"
        danger
        busy={busy}
        refused={refused('move')}
        onCancel={() => setAsking(false)}
        onConfirm={(reason) => void move('Suspended', reason)}
      />
    </div>
  );
}

export function CoordinationPage() {
  const { tenantId, project, live, busy, run, campaigns, mcp, setCampaigns, refresh } = useWorkspace();
  const [form, setForm] = useState({
    baselineId: '',
    objective: '',
    targetId: '',
  });
  const [confirmStart, setConfirmStart] = useState(false);
  // The objective is suggested from the chosen plan version; it only becomes the owner's text once they edit it.
  const [objectiveEdited, setObjectiveEdited] = useState(false);
  const [baselines, setBaselines] = useState<PlanBaselineSummary[]>([]);
  const [planStatus, setPlanStatus] = useState<PlanStatus | null>(null);
  /** The address whose plan versions were read. Before that the page does not know whether there are any. */
  const [readFrom, setReadFrom] = useState<string | null>(null);
  const [channels, setChannels] = useState<CoordinationChannel[]>([]);
  const [selectedChannelId, setSelectedChannelId] = useState<string>('');
  const [messages, setMessages] = useState<CoordinationMessage[]>([]);
  const [messagesError, setMessagesError] = useState<string | null>(null);
  const [codebaseTargets, setCodebaseTargets] = useState<CodebaseTarget[]>([]);

  const base = tenantId && project ? `/tenants/${tenantId}/projects/${project.id}/coordination` : undefined;

  const load = useCallback(async () => {
    if (!base) {
      setBaselines([]);
      setPlanStatus(null);
      setChannels([]);
      setSelectedChannelId('');
      setMessages([]);
      setCodebaseTargets([]);
      return;
    }
    try {
      const [list, status, channelPayload, targets] = await Promise.all([
        apiFetch<PlanBaselineSummary[]>(`${base}/baselines`),
        apiFetch<PlanStatus>(`${base}/plan-status`),
        apiFetch<unknown>(`${base}/channels`).catch(() => []),
        apiFetch<CodebaseTarget[]>(`${base}/codebase-targets`).catch(() => []),
      ]);
      const safeList = Array.isArray(list) ? list : [];
      setBaselines(safeList);
      setPlanStatus(status && Array.isArray(status.campaigns) ? status : null);
      const nextChannels = asChannelList(channelPayload);
      setChannels(nextChannels);
      setSelectedChannelId((current) => {
        if (current && nextChannels.some((channel) => channel.id === current)) return current;
        return nextChannels[0]?.id ?? '';
      });
      const safeTargets = Array.isArray(targets) ? targets : [];
      setCodebaseTargets(safeTargets);
      setForm((current) => ({
        ...current,
        baselineId: current.baselineId || safeList[0]?.id || '',
        // Somebody may have retired the chosen one in the meantime.
        targetId: (safeTargets.find((target) => target.id === current.targetId) ?? safeTargets.find((target) => target.isPrimary) ?? safeTargets[0])?.id ?? '',
      }));
    } catch {
      setBaselines([]);
      setPlanStatus(null);
      setChannels([]);
      setSelectedChannelId('');
      setMessages([]);
      setCodebaseTargets([]);
    } finally {
      setReadFrom(base);
    }
  }, [base]);

  useEffect(() => {
    void load();
  }, [load]);

  useEffect(() => {
    if (!base || !selectedChannelId) {
      setMessages([]);
      setMessagesError(null);
      return;
    }
    let cancelled = false;
    apiFetch<unknown>(`${base}/channels/${selectedChannelId}/messages?afterSequence=0&limit=200`)
      .then((payload) => {
        if (cancelled) return;
        setMessages(asMessageList(payload).sort((a, b) => a.sequence - b.sequence));
        setMessagesError(null);
      })
      .catch((err: unknown) => {
        if (cancelled) return;
        setMessages([]);
        setMessagesError(err instanceof Error ? err.message : 'Could not load channel messages.');
      });
    return () => {
      cancelled = true;
    };
  }, [base, selectedChannelId]);

  const chosenBaseline = baselines.find((b) => b.id === form.baselineId);
  const suggestedObjective = chosenBaseline ? `Deliver plan version ${versionName(chosenBaseline.version, chosenBaseline.planVersion)}: ${chosenBaseline.goal}` : '';
  const objective = objectiveEdited ? form.objective : suggestedObjective;
  const reading = live && Boolean(base) && readFrom !== base;
  const isReplaced = (version: number) => planStatus !== null && version < planStatus.currentPlanVersion;
  const offCurrentPlan = campaignsStillOnOlderPlan(planStatus?.campaigns);

  async function startCampaign() {
    if (!base || !form.baselineId || !form.targetId) return;
    await run(async () => {
      const campaign = await apiFetch<{ id: string }>(`${base}/campaigns`, {
        method: 'POST',
        body: JSON.stringify({
          baselineId: form.baselineId,
          codebaseTargetIds: [form.targetId],
          objective,
          executionMode: 'Mediated',
          idempotencyKey: `studio-${Date.now()}`,
        }),
      });
      await apiFetch(`${base}/campaigns/${campaign.id}/transition`, {
        method: 'POST',
        body: JSON.stringify({
          targetState: 'Active',
          reason: 'Started from Owner Studio',
          expectedVersion: 1,
          idempotencyKey: `activate-${Date.now()}`,
        }),
      });
      const next = await apiFetch<Campaign[]>(`${base}/campaigns`);
      setCampaigns(next);
      setForm((current) => ({ ...current, objective: '' }));
      setObjectiveEdited(false);
      await refresh();
    });
    setConfirmStart(false);
    await load();
  }

  function onSubmit(event: FormEvent) {
    event.preventDefault();
    setConfirmStart(true);
  }

  return (
    <div className="grid gap-6 xl:grid-cols-2">
      <Panel title="Execution campaigns" subtitle="Agents working together on one locked plan version, each campaign from one pinned commit.">
        {campaigns.length === 0 ? (
          <EmptyState label="No campaigns yet." />
        ) : (
          <div className="divide-y divide-[var(--line)]">
            {campaigns.map((campaign) => (
              <CampaignRow
                key={campaign.id}
                campaign={campaign}
                onCurrentPlan={planStatus?.campaigns.find((entry) => entry.id === campaign.id)?.onCurrentPlan}
                base={base}
                onChanged={async () => {
                  await refresh();
                  await load();
                }}
              />
            ))}
          </div>
        )}
        {project?.mayManage === false ? (
          <p className="border-t border-[var(--line)] px-5 py-4 text-sm text-[var(--muted)]">An Owner or Admin starts and stops campaigns.</p>
        ) : (
        <form onSubmit={onSubmit} className="space-y-3 border-t border-[var(--line)] p-5">
          <h3 className="text-sm font-semibold">Start a campaign on a locked plan version</h3>
          <p className="text-xs text-[var(--muted)]">
            Locking a new version happens on the{' '}
            <Link className="font-semibold text-[var(--signal)] hover:underline" to="/plan-versions">Plan versions</Link> page.
            Here you pick a version that is already locked and start execution against it.
          </p>
          {reading ? <p className="text-xs text-[var(--muted)]">Loading the plan versions…</p> : baselines.length === 0 ? (
            <p className="rounded-lg border border-amber-200 bg-amber-50 px-3 py-2 text-xs text-amber-900">
              No plan version has been locked yet.{' '}
              <Link className="font-semibold underline" to="/plan-versions">Lock version 1 first →</Link>
            </p>
          ) : (
            <label className="block text-xs font-semibold">
              Plan version to build against
              <select className="field mt-1 w-full" required value={form.baselineId}
                onChange={(e) => setForm({ ...form, baselineId: e.target.value })}>
                {baselines.map((b) => (
                  <option key={b.id} value={b.id} disabled={isReplaced(b.planVersion)}>
                    v{versionName(b.version, b.planVersion)}{b.planVersion === planStatus?.currentPlanVersion ? ' (current)' : isReplaced(b.planVersion) ? ' (replaced)' : ''} · {b.goal}
                  </option>
                ))}
              </select>
            </label>
          )}
          {chosenBaseline && isReplaced(chosenBaseline.planVersion) ? (
            <p className="text-xs text-amber-800" role="status">
              Version {versionName(chosenBaseline.version, chosenBaseline.planVersion)} was replaced by version {versionName(planStatus?.currentVersion, planStatus?.currentPlanVersion)}. New work starts on the current version.
            </p>
          ) : null}
          <label className="block text-xs font-semibold">
            Campaign objective
            <input
              required
              className="field mt-1"
              value={objective}
              onChange={(e) => {
                setObjectiveEdited(true);
                setForm({ ...form, objective: e.target.value });
              }}
            />
            <span className="mt-1 block font-normal text-[var(--muted)]">Suggested from the plan version. Change it only if you want different wording.</span>
          </label>
          {reading ? null : codebaseTargets.length > 0 ? (
            <div>
              <label className="block text-xs font-semibold">
                Repository and commit to start from
                <select
                  className="field mt-1 w-full"
                  value={form.targetId}
                  onChange={(e) => setForm({ ...form, targetId: e.target.value })}
                >
                  {codebaseTargets.map((target) => (
                    <option key={target.id} value={target.id}>
                      {target.repositoryId} @ {target.targetBranch} ({target.baseCommitSha.slice(0, 7)}){target.isPrimary ? ', primary' : ''}
                    </option>
                  ))}
                </select>
              </label>
              <Link className="mt-1 inline-block text-xs font-semibold text-[var(--signal)] hover:underline" to="/source-control#repositories">Manage on Source control</Link>
            </div>
          ) : (
            <p className="rounded-lg border border-amber-200 bg-amber-50 px-3 py-2 text-xs text-amber-900">
              There is no repository to start from. An agent adds one when it connects, or you{' '}
              <Link className="font-semibold underline" to="/source-control#repositories">add it on Source control</Link>.
            </p>
          )}
          <button className="btn btn-primary" disabled={!live || busy || !form.baselineId || !form.targetId || (chosenBaseline !== undefined && isReplaced(chosenBaseline.planVersion))}>Start campaign</button>
        </form>
        )}
      </Panel>

      <div className="space-y-6">
        <Panel title="Plan version" subtitle="Manage locking, drift and history on the Plan versions page.">
          <div className="space-y-3 p-5 text-sm">
            <p>
              Current version{' '}
              <span className="font-mono font-semibold text-[var(--ink)]">
                {reading ? '…' : !planStatus || planStatus.currentPlanVersion === 0 ? 'none locked' : `v${versionName(planStatus.currentVersion, planStatus.currentPlanVersion)}`}
              </span>
            </p>
            {reading ? null : offCurrentPlan.length > 0 ? (
              <p className="text-amber-900" role="status">
                {offCurrentPlan.length} campaign{offCurrentPlan.length === 1 ? ' is' : 's are'} still on an older version.
              </p>
            ) : (
              <p className="text-[var(--muted)]">Every active campaign is on the current version.</p>
            )}
            <Link className="btn btn-ghost inline-flex text-xs" to="/plan-versions">Open Plan versions →</Link>
          </div>
        </Panel>

        <Panel
          title="Channels"
          subtitle="Durable agent messages. Knowledge/Relations/Work payloads here are logs, not published plan records."
          actions={
            <Link className="text-xs font-semibold text-[var(--signal)] hover:underline" to="/live">
              Live operations →
            </Link>
          }
        >
          {channels.length === 0 ? (
            <EmptyState label="No coordination channels yet. Execution agents create them with open_channel." />
          ) : (
            <div className="divide-y divide-[var(--line)]">
              {channels.map((channel) => (
                <Row
                  key={channel.id}
                  title={`${channel.channelType} · ${shortId(channel.id)}`}
                  subtitle={`${channel.sequenceHighWatermark} messages · ${formatWhen(channel.createdAt)}`}
                  meta={<StateBadge value={channel.visibility} />}
                  active={selectedChannelId === channel.id}
                  onClick={() => setSelectedChannelId(channel.id)}
                />
              ))}
            </div>
          )}
        </Panel>

        <Panel
          title="Channel messages"
          subtitle={
            selectedChannelId
              ? `Payloads posted to ${shortId(selectedChannelId)}. These are not Knowledge items until Plan review.`
              : 'Select a channel to read what the agent posted.'
          }
        >
          {messagesError ? (
            <p className="px-5 py-4 text-sm text-[var(--danger)]" role="alert">
              {messagesError}
            </p>
          ) : messages.length === 0 ? (
            <EmptyState label="No messages in this channel yet." />
          ) : (
            <ol className="divide-y divide-[var(--line)]">
              {messages.map((message) => {
                const raw = messagePayloadText(message);
                const pretty = prettyCoordinationPayload(raw);
                return (
                  <li key={message.id} className="px-5 py-4">
                    <div className="flex flex-wrap items-center justify-between gap-2">
                      <p className="text-sm font-semibold">
                        {message.messageType} · seq {message.sequence}
                      </p>
                      <span className="text-xs text-[var(--muted)]">{formatWhen(message.createdAt)}</span>
                    </div>
                    <p className="mt-1 text-xs text-[var(--muted)]">{summarizeCoordinationPayload(raw)}</p>
                    {pretty ? (
                      <pre className="mt-3 max-h-64 overflow-auto rounded-lg bg-[var(--paper)] p-3 font-mono text-[11px] leading-relaxed text-[var(--ink)]">
                        {pretty}
                      </pre>
                    ) : null}
                  </li>
                );
              })}
            </ol>
          )}
        </Panel>

        <Panel title="Project MCP" subtitle="Mandatory agent-to-platform coordination interface.">
          {mcp ? (
            <div className="space-y-3 p-5">
              <p className="font-mono text-xs text-[var(--muted)]">{mcp.serviceRef}</p>
              {(mcp.capabilities ?? []).map((capability) => (
                <div key={capability} className="rounded-lg bg-teal-50 px-3 py-2 text-sm text-teal-950">
                  {capability}
                </div>
              ))}
            </div>
          ) : (
            <EmptyState label="Connect a live tenant to inspect MCP capabilities." />
          )}
        </Panel>
      </div>

      <ConfirmDialog
        open={confirmStart}
        title="Start coordination campaign?"
        body={`This starts a campaign on plan version ${versionName(chosenBaseline?.version, chosenBaseline?.planVersion)} (${chosenBaseline?.goal ?? ''}) and activates it right away. Source content is never stored in DevWeave (UI-06).`}
        confirmLabel="Start campaign"
        busy={busy}
        onCancel={() => setConfirmStart(false)}
        onConfirm={startCampaign}
      />
    </div>
  );
}
