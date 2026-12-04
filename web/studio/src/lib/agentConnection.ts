/**
 * The one paste a desktop agent needs the first time: the API key secret, the address that
 * exchanges it for a bearer, and the application MCP address. The secret is the body of the
 * exchange call. MCP calls then use the bearer, not this secret.
 */
export function agentConnectionPaste(input: {
  origin: string;
  tenantId: string;
  credentialId: string;
  secret: string;
  projectId?: string | null;
}): string {
  const origin = input.origin.replace(/\/$/, '');
  const exchangeUrl = `${origin}/tenants/${input.tenantId}/agent-credentials/${input.credentialId}/authenticate`;
  const mcpUrl = input.projectId
    ? `${origin}/tenants/${input.tenantId}/projects/${input.projectId}/mcp/rpc`
    : null;
  return JSON.stringify(
    {
      secret: input.secret,
      exchangeUrl,
      mcpUrl,
    },
    null,
    2,
  );
}
