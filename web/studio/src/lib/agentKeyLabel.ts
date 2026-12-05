import { agentListLabel } from './agentAlias';

const genericPurposes: Record<string, string> = {
  'mcp-planning': 'planning',
  'mcp-execution': 'execution',
  'mcp-solo': 'solo',
  'mcp-runtime': 'runtime',
};

/** True when the label is blank or one of the old preset words that do not name an agent. */
export function isGenericKeyLabel(label: string): boolean {
  const trimmed = label.trim().toLowerCase();
  return trimmed.length === 0 || trimmed in genericPurposes;
}

/** Stored name for a new key: the agent, then what the key is for. */
export function defaultKeyLabel(
  agent: { email: string; alias?: string | null },
  purpose: string,
): string {
  return `${agentListLabel(agent)} · ${purpose.trim() || 'runtime'}`;
}

/**
 * How a key is shown. Existing mcp-planning / mcp-runtime rows keep their stored label
 * and gain the agent in front, so the row names both. A label that already starts with
 * the agent is left as it is.
 */
export function agentKeyTitle(
  agent: { email: string; alias?: string | null },
  label: string,
): string {
  const who = agentListLabel(agent);
  const trimmed = label.trim();
  const purpose = genericPurposes[trimmed.toLowerCase()];
  if (purpose) return `${who} · ${purpose}`;
  if (trimmed.toLowerCase().startsWith(`${who.toLowerCase()} ·`)) return trimmed;
  return trimmed.length > 0 ? `${who} · ${trimmed}` : who;
}
