import { agentListLabel } from './agentAlias';

const genericPurposes: Record<string, string> = {
  'mcp-planning': 'planning',
  'mcp-execution': 'execution',
  'mcp-solo': 'solo',
  'mcp-runtime': 'runtime',
};

const roleWords: Record<string, string> = {
  planning: 'Planning',
  execution: 'Execution',
  solo: 'Solo',
  runtime: 'Runtime',
};

export type KeyRelation = 'Design' | 'Execution' | 'Solo' | 'Other';

/** The role a new key should be named with. Design is the planning preset. */
export function keyPurposeForRelation(relation?: KeyRelation | null): 'planning' | 'execution' | 'solo' | 'runtime' {
  if (relation === 'Design') return 'planning';
  if (relation === 'Execution') return 'execution';
  if (relation === 'Solo') return 'solo';
  return 'runtime';
}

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

function purposeOf(agent: { email: string; alias?: string | null }, label: string): string | null {
  const trimmed = label.trim();
  const generic = genericPurposes[trimmed.toLowerCase()];
  if (generic) return generic;
  const who = agentListLabel(agent);
  const prefix = `${who.toLowerCase()} · `;
  if (trimmed.toLowerCase().startsWith(prefix)) return trimmed.slice(prefix.length).trim().toLowerCase();
  return null;
}

/**
 * Role word for a key row: Planning, Execution, or Solo.
 * mcp-runtime has no preset of its own, so it uses the agent's relation on this application.
 * A custom label is shown as written.
 */
export function agentKeyTitle(
  agent: { email: string; alias?: string | null },
  label: string,
  relation?: KeyRelation | null,
): string {
  const purpose = purposeOf(agent, label);
  if (purpose === 'runtime') {
    const fromRelation = keyPurposeForRelation(relation);
    return roleWords[fromRelation];
  }
  if (purpose && roleWords[purpose]) return roleWords[purpose];
  const trimmed = label.trim();
  return trimmed.length > 0 ? trimmed : agentListLabel(agent);
}
