import { cleanup, render, screen } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { EvidencePage } from '../src/pages/EvidencePage';

const record = (over: object) => ({ id: 'e1', type: 'test-result', relatedCriterion: 'AC-1: A customer gets a confirmation.', reviewState: 'Unreviewed', ...over });
vi.mock('../src/workspace/WorkspaceContext', () => ({
  useWorkspace: () => ({
    live: true, busy: false, tenantId: 't1', project: { id: 'p1' }, run: async (work: () => Promise<unknown>) => work(), refresh: async () => undefined, setEvidence: vi.fn(),
    evidence: [record({ testResult: { workItemId: 'w', criterionKey: 'AC-1', succeeded: true, checked: 'I ordered a cake.', happened: 'A confirmation appeared.', notChecked: 'Paying.', passed: 3, failed: 0, skipped: 1, commitSha: 'abcdef1234', runUrl: 'https://ci.example/run/1' } })],
  }),
}));

afterEach(() => cleanup());

describe('a test result on the Evidence page', () => {
  it('says in words what was checked, what happened and what was not', () => {
    render(<MemoryRouter><EvidencePage /></MemoryRouter>);
    expect(screen.getByText('Tests passed')).toBeTruthy();
    expect(screen.getByText('I ordered a cake.')).toBeTruthy();
    expect(screen.getByText('Paying.')).toBeTruthy();
    expect(screen.getByText(/3 passed, 0 failed, 1 skipped · commit abcdef1/)).toBeTruthy();
    expect(screen.getByRole('link', { name: 'See the run ↗' }).getAttribute('href')).toBe('https://ci.example/run/1');
  });
});
