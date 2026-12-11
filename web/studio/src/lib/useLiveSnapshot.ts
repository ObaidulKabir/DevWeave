import { useCallback, useEffect, useRef, useState } from 'react';
import { useWorkspace } from '../workspace/WorkspaceContext';
import { ApiError, apiFetch } from './api';
import { asChannelList, asMessageList } from './coordination';
import type { AgentStop, Campaign, CoordinationMessage, HistoryEntry, Lease, PlanStatus, Runtime, WorkItem, WorkPackageStatus } from './types';

/** How many steps of the history are read. */
export const STEPS = 200;

export interface LiveSnapshot {
  plan: PlanStatus | null;
  runtimes: Runtime[];
  /** Agents an Owner or Admin stopped. */
  stopped: Set<string>;
  leases: Lease[];
  packages: WorkPackageStatus[];
  workItems: WorkItem[];
  history: HistoryEntry[];
  messages: CoordinationMessage[];
  /** When it was read. */
  at: number;
}

const asList = <T,>(value: unknown): T[] => (Array.isArray(value) ? (value as T[]) : []);

/**
 * What is going on in the project, asked again every `pollMs` while the page is looked at. The history and the messages change less
 * often and are more to read, so they are asked for every `stepsEvery` times.
 */
export function useLiveSnapshot({ pollMs, stepsEvery = 1, messages: withMessages = false }: { pollMs: number; stepsEvery?: number; messages?: boolean }): {
  snapshot: LiveSnapshot | null;
  /** What to tell the reader when a part could not be read. */
  problem: string | null;
} {
  const { tenantId, project, live } = useWorkspace();
  const projectId = project?.id;
  const [snapshot, setSnapshot] = useState<LiveSnapshot | null>(null);
  const [problem, setProblem] = useState<string | null>(null);
  const slow = useRef<{ round: number; history: HistoryEntry[]; messages: CoordinationMessage[] }>({ round: 0, history: [], messages: [] });

  useEffect(() => {
    setSnapshot(null);
    setProblem(null);
    slow.current = { round: 0, history: [], messages: [] };
  }, [tenantId, projectId, live]);

  const read = useCallback(async (): Promise<{ next: LiveSnapshot; problem: string | null } | null> => {
    if (!live || !tenantId || !projectId) return null;
    const base = `/tenants/${tenantId}/projects/${projectId}`;
    let failed: string | null = null;
    const soft = async <T,>(path: string, fallback: T): Promise<T> => {
      try {
        return await apiFetch<T>(path);
      } catch (error) {
        failed = error instanceof ApiError && error.status === 401
          ? 'You are signed out. Sign in again to see what is going on.'
          : 'Some of this could not be read, so it may be incomplete. It is tried again by itself.';
        return fallback;
      }
    };

    const campaigns = asList<Campaign>(await soft(`${base}/coordination/campaigns`, []));
    const [plan, runtimes, stops, leases, workItems, ...packages] = await Promise.all([
      soft<PlanStatus | null>(`${base}/coordination/plan-status`, null),
      soft<unknown>(`${base}/coordination/runtimes`, []),
      soft<unknown>(`${base}/coordination/stops`, []),
      soft<unknown>(`${base}/coordination/leases`, []),
      soft<unknown>(`${base}/work-items`, []),
      ...campaigns.filter((campaign) => ['Active', 'Proposed'].includes(campaign.status)).map((campaign) => soft<unknown>(`${base}/coordination/campaigns/${campaign.id}/packages`, [])),
    ]);
    if (slow.current.round % stepsEvery === 0) {
      const [history, channels] = await Promise.all([
        soft<unknown>(`${base}/history?limit=${STEPS}`, slow.current.history),
        withMessages ? soft<unknown>(`${base}/coordination/channels`, []) : [],
      ]);
      const busy = asChannelList(channels).filter((channel) => channel.sequenceHighWatermark > 0).slice(0, 12);
      const pages = await Promise.all(busy.map((channel) =>
        soft<unknown>(`${base}/coordination/channels/${channel.id}/messages?afterSequence=${Math.max(0, channel.sequenceHighWatermark - 20)}&limit=20`, [])));
      slow.current = { ...slow.current, history: asList(history), messages: pages.flatMap(asMessageList) };
    }
    slow.current.round += 1;

    return {
      problem: failed,
      next: {
        plan,
        runtimes: asList(runtimes),
        stopped: new Set(asList<AgentStop>(stops).map((stop) => stop.agentId)),
        leases: asList(leases),
        packages: packages.flatMap((batch) => asList<WorkPackageStatus>(batch)),
        workItems: asList(workItems),
        history: slow.current.history,
        messages: slow.current.messages,
        at: Date.now(),
      },
    };
  }, [live, tenantId, projectId, stepsEvery, withMessages]);

  useEffect(() => {
    let cancelled = false;
    let timer: number | undefined;
    const round = async () => {
      // Nobody looks at a hidden page.
      if (!document.hidden) {
        const answer = await read();
        if (cancelled) return;
        if (answer) {
          setSnapshot(answer.next);
          setProblem(answer.problem);
        }
      }
      timer = window.setTimeout(() => void round(), pollMs);
    };
    const back = () => {
      if (document.hidden) return;
      window.clearTimeout(timer);
      void round();
    };
    void round();
    document.addEventListener('visibilitychange', back);
    return () => {
      cancelled = true;
      window.clearTimeout(timer);
      document.removeEventListener('visibilitychange', back);
    };
  }, [read, pollMs]);

  return { snapshot, problem };
}
