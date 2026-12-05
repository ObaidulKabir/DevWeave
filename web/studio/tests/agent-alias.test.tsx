import { describe, expect, it } from 'vitest';
import { agentListLabel } from '../src/lib/agentAlias';

describe('agentListLabel', () => {
  it('shows the alias as the list label and keeps the email when the alias is blank', () => {
    expect(agentListLabel({ email: 'builder@agents.devweave.local', alias: '  Builder  ' })).toBe('Builder');
    expect(agentListLabel({ email: 'builder@agents.devweave.local', alias: '   ' })).toBe('builder@agents.devweave.local');
    expect(agentListLabel({ email: 'builder@agents.devweave.local', alias: null })).toBe('builder@agents.devweave.local');
    expect(agentListLabel({ email: 'builder@agents.devweave.local' })).toBe('builder@agents.devweave.local');
  });
});
