import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { WorkProof } from '../src/components/work/WorkProof';
import type { KnowledgeItem } from '../src/lib/types';

const apiFetch = vi.hoisted(() => vi.fn());
vi.mock('../src/lib/api', async (original) => ({ ...(await original<typeof import('../src/lib/api')>()), apiFetch }));
const workspace = vi.hoisted(() => ({ current: {} as Record<string, unknown> }));
vi.mock('../src/workspace/WorkspaceContext', () => ({ useWorkspace: () => workspace.current }));

const basis = (current: string) => ({ id: 'k1', key: 'REQ-1', title: 'Order', currentRevisionId: current }) as unknown as KnowledgeItem;
const content = JSON.stringify({ acceptanceCriteria: [{ id: 'AC-1', statement: 'A customer gets a confirmation.' }, { id: 'AC-2', statement: 'A full day is refused.' }] });
const record = (over: object = {}) => ({
  id: 'e1', type: 'test-result', relatedCriterion: 'AC-1: x', reviewState: 'Unreviewed', criterionItemId: 'k1', criterionRevisionId: 'r1',
  testResult: { workItemId: 'w1', criterionKey: 'AC-1', succeeded: true, checked: 'I ordered a cake.', happened: 'Confirmed.', notChecked: 'Paying.', passed: 2, failed: 0, skipped: 0 }, ...over,
});
const run = async (work: () => Promise<unknown>) => work();
let setEvidence: ReturnType<typeof vi.fn>;

function open(evidence: object[], current = 'r1', mayManage = true) {
  workspace.current = { tenantId: 't1', project: { id: 'p1', mayManage }, live: true, busy: false, run, evidence, setEvidence };
  render(<WorkProof workItemId="w1" pinned={[{ basis: basis(current), revisionId: 'r1' }]} />);
}

beforeEach(() => {
  setEvidence = vi.fn();
  apiFetch.mockReset();
  apiFetch.mockImplementation((path: string) => Promise.resolve(path.endsWith('/revisions') ? [{ id: 'r1', content }] : { id: 'e1' }));
});
afterEach(() => cleanup());

describe('the proof of a piece of work', () => {
  it('shows every criterion, what was recorded for it, and that nothing is proven until it is accepted', async () => {
    open([record(), record({ id: 'other', testResult: { workItemId: 'w2', criterionKey: 'AC-2', succeeded: true, checked: 'Elsewhere', happened: 'x', notChecked: 'x', passed: 1, failed: 0, skipped: 0 } })]);
    expect(await screen.findByText('0 of 2 criteria have accepted proof.')).toBeTruthy();
    expect(screen.getByText('I ordered a cake.')).toBeTruthy();
    expect(screen.getByText('No proof recorded yet for REQ-1 AC-2.')).toBeTruthy();
    expect(screen.queryByText('A full day is refused.')).toBeNull();
    expect(screen.queryByText('Elsewhere')).toBeNull();
    fireEvent.click(screen.getByRole('button', { name: 'Accept proof…' }));
    fireEvent.click(within(screen.getByRole('dialog')).getByRole('button', { name: 'Accept' }));
    await waitFor(() => expect(setEvidence).toHaveBeenCalled());
    expect(JSON.parse(apiFetch.mock.calls.find(([path]) => String(path).endsWith('/review'))![1].body).state).toBe('Accepted');
  });

  it('counts accepted proof, but not for a text that has changed since', async () => {
    open([record({ reviewState: 'Accepted' })]);
    expect(await screen.findByText('1 of 2 criteria have accepted proof.')).toBeTruthy();
    cleanup();
    open([record({ reviewState: 'Accepted' })], 'r2');
    expect(await screen.findByText('0 of 2 criteria have accepted proof.')).toBeTruthy();
    expect(screen.getByText('For an older text')).toBeTruthy();
  });

  it('says what GitHub says about the same commit, and points out when it disagrees', async () => {
    const sha = 'a'.repeat(40);
    const withSha = (over: object) => record({ ...over, testResult: { ...record().testResult, commitSha: sha } });
    open([withSha({ gitHub: { state: 'Failed', failed: ['unit'] } })]);
    expect(await screen.findByText('GitHub disagrees: its tests failed: unit.')).toBeTruthy();
    cleanup();
    open([withSha({ gitHub: { state: 'Passed', failed: [] } })]);
    expect(await screen.findByText('GitHub agrees: its tests passed.')).toBeTruthy();
    cleanup();
    open([withSha({ gitHub: { state: 'NotReported', failed: [] } })]);
    expect(await screen.findByText('GitHub has not reported on this commit.')).toBeTruthy();
    cleanup();
    open([record({ gitHub: { state: 'NotReported', failed: [] } })]);
    expect(await screen.findByText(/full commit id is missing/)).toBeTruthy();
  });

  it('gives a member no decision', async () => {
    open([record()], 'r1', false);
    await screen.findByText('I ordered a cake.');
    expect(screen.queryByRole('button', { name: /proof/ })).toBeNull();
  });
});
