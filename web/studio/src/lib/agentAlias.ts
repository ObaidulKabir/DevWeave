/** Matches Principal.MaxAliasLength (the same limit as a project key). */
export const agentAliasMaxLength = 100;

/** Primary label on the simplified agent list. Email remains the identity when no name is set. */
export function agentListLabel(agent: { email: string; alias?: string | null }): string {
  const alias = agent.alias?.trim() ?? '';
  return alias.length > 0 ? alias : agent.email;
}
