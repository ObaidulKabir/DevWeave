import { cleanup, render, screen, within } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { EvidencePage } from '../src/pages/EvidencePage';

const record = (id: string, over: object) => ({ id, type: 'test-result', relatedCriterion: `${id} criterion`, reviewState: 'Accepted', criterionItemId: 'k1', criterionRevisionId: 'r1', ...over });
const workspace = vi.hoisted(() => ({ current: {} as Record<string, unknown> }));
vi.mock('../src/workspace/WorkspaceContext', () => ({ useWorkspace: () => workspace.current }));

const show = (current: string) => {
  workspace.current = {
    live: true, busy: false, tenantId: 't1', project: { id: 'p1' }, run: async () => undefined, setEvidence: vi.fn(), knowledge: [{ id: 'k1', currentRevisionId: current }],
    evidence: [record('old', { testResult: { workItemId: 'w1', criterionKey: 'AC-1', succeeded: true, checked: 'x', happened: 'x', notChecked: 'x', passed: 1, failed: 0, skipped: 0 } }), record('waiting', { reviewState: 'Unreviewed' })],
  };
  render(<MemoryRouter><EvidencePage /></MemoryRouter>);
};

afterEach(() => cleanup());

describe('proof for an older text', () => {
  it('lists accepted proof whose criterion has changed since, with the way to the work', () => {
    show('r2');
    const list = within(screen.getByRole('list', { name: 'Proof for an older text' }));
    expect(list.getAllByRole('listitem')).toHaveLength(1);
    expect(list.getByText('old criterion')).toBeTruthy();
    expect(list.getByRole('link', { name: 'Look at the work' }).getAttribute('href')).toBe('/work?item=w1');
  });

  it('says nothing while every accepted proof is for the current text', () => {
    show('r1');
    expect(screen.queryByRole('list', { name: 'Proof for an older text' })).toBeNull();
  });
});
