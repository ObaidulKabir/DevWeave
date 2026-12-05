import { describe, expect, it } from 'vitest';
import { agentKeyTitle, defaultKeyLabel, isGenericKeyLabel, keyPurposeForRelation } from '../src/lib/agentKeyLabel';

const agent = { email: 'AGAgent@prospectbd.com', alias: null as string | null };

describe('agentKeyTitle', () => {
  it('shows Planning, Execution, or Solo instead of the mcp preset names', () => {
    expect(agentKeyTitle(agent, 'mcp-planning')).toBe('Planning');
    expect(agentKeyTitle(agent, 'mcp-execution')).toBe('Execution');
    expect(agentKeyTitle(agent, 'mcp-solo')).toBe('Solo');
    expect(agentKeyTitle(agent, 'AGAgent@prospectbd.com · planning')).toBe('Planning');
  });

  it('shows the agent relation for an mcp-runtime key', () => {
    expect(agentKeyTitle(agent, 'mcp-runtime', 'Design')).toBe('Planning');
    expect(agentKeyTitle(agent, 'mcp-runtime', 'Execution')).toBe('Execution');
    expect(agentKeyTitle(agent, 'mcp-runtime', 'Solo')).toBe('Solo');
    expect(agentKeyTitle(agent, 'mcp-runtime', 'Other')).toBe('Runtime');
    expect(agentKeyTitle(agent, 'mcp-runtime')).toBe('Runtime');
  });

  it('keeps a custom label', () => {
    expect(agentKeyTitle(agent, 'laptop')).toBe('laptop');
    expect(isGenericKeyLabel('mcp-solo')).toBe(true);
    expect(isGenericKeyLabel('laptop')).toBe(false);
  });

  it('names a new key from the agent relation', () => {
    expect(keyPurposeForRelation('Design')).toBe('planning');
    expect(keyPurposeForRelation('Solo')).toBe('solo');
    expect(defaultKeyLabel(agent, keyPurposeForRelation('Execution'))).toBe('AGAgent@prospectbd.com · execution');
  });
});
