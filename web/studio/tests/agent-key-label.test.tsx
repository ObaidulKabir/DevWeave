import { describe, expect, it } from 'vitest';
import { agentKeyTitle, defaultKeyLabel, isGenericKeyLabel } from '../src/lib/agentKeyLabel';

const agent = { email: 'AGAgent@prospectbd.com', alias: null as string | null };

describe('agentKeyTitle', () => {
  it('pairs the agent with a generic key label', () => {
    expect(agentKeyTitle(agent, 'mcp-planning')).toBe('AGAgent@prospectbd.com · planning');
    expect(agentKeyTitle(agent, 'mcp-runtime')).toBe('AGAgent@prospectbd.com · runtime');
    expect(agentKeyTitle({ email: agent.email, alias: 'Builder' }, 'mcp-execution')).toBe('Builder · execution');
  });

  it('keeps a custom label and does not repeat an agent that is already in the name', () => {
    expect(agentKeyTitle(agent, 'laptop')).toBe('AGAgent@prospectbd.com · laptop');
    expect(agentKeyTitle(agent, 'AGAgent@prospectbd.com · runtime')).toBe('AGAgent@prospectbd.com · runtime');
  });

  it('names a new key after the agent', () => {
    expect(defaultKeyLabel(agent, 'runtime')).toBe('AGAgent@prospectbd.com · runtime');
    expect(isGenericKeyLabel('mcp-solo')).toBe(true);
    expect(isGenericKeyLabel('laptop')).toBe(false);
  });
});
