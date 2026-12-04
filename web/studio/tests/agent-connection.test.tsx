import { describe, expect, it } from 'vitest';
import { agentConnectionPaste } from '../src/lib/agentConnection';

describe('agent connection paste', () => {
  it('puts the secret, the exchange address, and the MCP address in one copy', () => {
    const text = agentConnectionPaste({
      origin: 'https://devweave.example',
      tenantId: 'tenant-1',
      credentialId: 'key-1',
      secret: 'secret-value',
      projectId: 'app-1',
    });
    expect(JSON.parse(text)).toEqual({
      secret: 'secret-value',
      exchangeUrl: 'https://devweave.example/tenants/tenant-1/agent-credentials/key-1/authenticate',
      mcpUrl: 'https://devweave.example/tenants/tenant-1/projects/app-1/mcp/rpc',
    });
  });
});
