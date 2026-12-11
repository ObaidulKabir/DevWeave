import type { Runtime } from './types';
import { durationWords } from './workStatus';

/** An agent that made no call for this long is not shown as online any more. Every MCP call counts. */
const ONLINE_MS = 5 * 60_000;

export type Presence = 'online' | 'quiet' | 'disconnected';

export function presenceOf(runtime: Runtime, now = Date.now()): Presence {
  if (runtime.status !== 'Connected') return 'disconnected';
  const seen = lastSeen(runtime);
  return seen !== null && now - seen < ONLINE_MS ? 'online' : 'quiet';
}

export const isOnline = (runtime: Runtime, now = Date.now()) => presenceOf(runtime, now) === 'online';

/** "Online", "Last seen 2 hours ago" or "Disconnected". The same words on every page. */
export function presenceWords(runtime: Runtime, now = Date.now()): string {
  const presence = presenceOf(runtime, now);
  if (presence === 'online') return 'Online';
  if (presence === 'disconnected') return 'Disconnected';
  const seen = lastSeen(runtime);
  return seen === null ? 'Not seen yet' : `Last seen ${durationWords((now - seen) / 60_000)} ago`;
}

/** One answer for an agent with several runtimes: the one seen last. */
export function agentPresenceWords(runtimes: Runtime[], now = Date.now()): string {
  const connected = runtimes.filter((runtime) => runtime.status === 'Connected');
  if (connected.length === 0) return 'Not connected';
  return presenceWords(connected.reduce((best, runtime) => ((lastSeen(runtime) ?? 0) > (lastSeen(best) ?? 0) ? runtime : best)), now);
}

function lastSeen(runtime: Runtime): number | null {
  const at = new Date(runtime.lastHeartbeatAt ?? runtime.createdAt ?? '').getTime();
  return Number.isNaN(at) ? null : at;
}
