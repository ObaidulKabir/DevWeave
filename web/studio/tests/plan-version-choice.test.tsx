import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { versionName } from '../src/lib/plan';
import { loadStoppedWork } from '../src/lib/stoppedWork';
import { PlanVersionsPage } from '../src/pages/PlanVersionsPage';

const apiFetch = vi.hoisted(() => vi.fn());
vi.mock('../src/lib/api', () => ({ apiFetch, ApiError: class extends Error {}, describeFailure: (error: Error) => error.message }));
vi.mock('../src/workspace/WorkspaceContext', () => ({
  useWorkspace: () => ({
    tenantId: 't1', project: { id: 'p1', name: 'Shop', key: 'shop', mayManage: true }, live: true, busy: false, knowledge: [],
    run: async (work: () => Promise<unknown>) => work(), refresh: async () => undefined,
  }),
}));

const P = '/tenants/t1/projects/p1';
const effect = (id: string, what: string, why = 'Because.') => ({ workPackageId: id, objective: `Build ${id}`, effect: what, why });
const preview = {
  canLock: true, blockers: [], currentPlanVersion: 3, nextPlanVersion: 4, currentVersion: '1.2',
  items: [{ itemId: 'i', key: 'K-1', title: 'Cart', typeId: 'plan.requirement', revisionId: 'r', revisionNumber: 2 }],
  drift: { hasDrift: true, addedKeys: [], removedKeys: [], changedKeys: ['K-1'], staleWorkLinkKeys: [], activeCampaignIdsOnPriorBaselines: [] },
  advice: {
    suggested: 'Minor', why: 'It changes or adds details.',
    choices: [
      { kind: 'Minor', version: '1.3', effects: [effect('cart', 'ReadsAgain', 'K-1 changed, and this work builds it.'), effect('menu', 'GoesOn')] },
      { kind: 'Major', version: '2.0', effects: [effect('cart', 'Stops'), effect('menu', 'GoesOn')] },
    ],
  },
};
let answers: Record<string, unknown>;

describe('locking a minor or a major version', () => {
  beforeEach(() => {
    answers = {
      [`${P}/coordination/baselines/preview`]: preview,
      [`${P}/coordination/plan-status`]: { currentPlanVersion: 3, currentVersion: '1.2', currentBaselineId: 'b3', lockedAt: null, campaigns: [] },
    };
    apiFetch.mockReset();
    apiFetch.mockImplementation(async (path: string, init?: RequestInit) => (init?.method === 'POST' ? { id: 'new' } : answers[path] ?? []));
  });
  afterEach(cleanup);
  const show = () => render(<MemoryRouter><PlanVersionsPage /></MemoryRouter>);
  const sent = () => JSON.parse(String(apiFetch.mock.calls.find(([, init]) => init?.method === 'POST')![1].body));

  it('follows the suggestion and shows what happens to running work before the lock', async () => {
    show();
    const minor = (await screen.findByRole('radio', { name: /Minor: version 1\.3/ })) as HTMLInputElement;
    expect(minor.checked).toBe(true);
    expect(screen.getByText('Suggested because: It changes or adds details.')).toBeTruthy();
    const running = within(screen.getByRole('region', { name: 'What happens to running work' }));
    expect(running.getByText('Pauses until its agent has read the new text (1)')).toBeTruthy();
    expect(running.getByText('K-1 changed, and this work builds it.')).toBeTruthy();
    expect(running.getByText('Goes on as it is (1)')).toBeTruthy();
    expect(running.queryByText(/Stops until you decide/)).toBeNull();

    fireEvent.click(screen.getByRole('button', { name: 'Lock version 1.3' }));
    expect(within(screen.getByRole('dialog')).getByText(/No running work is stopped for a decision/)).toBeTruthy();
    fireEvent.click(within(screen.getByRole('dialog')).getByRole('button', { name: 'Lock version' }));
    await waitFor(() => expect(apiFetch.mock.calls.some(([, init]) => init?.method === 'POST')).toBe(true));
    expect(sent()).toEqual(expect.objectContaining({ kind: 'Minor', expectedPlanVersion: 4, goal: 'Plan version 1.3: updates K-1' }));
  });

  it('lets the owner pick the other one, and says what it stops', async () => {
    show();
    fireEvent.click(await screen.findByRole('radio', { name: /Major: version 2\.0/ }));
    expect(screen.getByText('Stops until you decide (1)')).toBeTruthy();
    fireEvent.click(screen.getByRole('button', { name: 'Lock version 2.0' }));
    expect(within(screen.getByRole('dialog')).getByText(/1 piece of work stops until you decide about it/)).toBeTruthy();
    fireEvent.click(within(screen.getByRole('dialog')).getByRole('button', { name: 'Lock version' }));
    await waitFor(() => expect(apiFetch.mock.calls.some(([, init]) => init?.method === 'POST')).toBe(true));
    expect(sent().kind).toBe('Major');
  });

  it('asks nothing about the first version', async () => {
    answers[`${P}/coordination/baselines/preview`] = { ...preview, currentPlanVersion: 0, nextPlanVersion: 1, currentVersion: null, advice: { suggested: 'Major', why: 'First.', choices: [{ kind: 'Major', version: '1.0', effects: [] }] } };
    show();
    expect(await screen.findByRole('button', { name: 'Lock version 1.0' })).toBeTruthy();
    expect(screen.queryByRole('radio')).toBeNull();
  });

  it('lists stopped work of a campaign that otherwise goes on, and not the work that goes on', async () => {
    answers[`${P}/impact-reports`] = [{ id: 'r1', analyzedAt: '2026-12-11T10:00:00Z', findings: [] }];
    answers[`${P}/coordination/plan-status`] = { currentPlanVersion: 4, currentBaselineId: 'b4', campaigns: [
      { id: 'c', baselineId: 'b3', status: 'Active', onCurrentPlan: true }, { id: 'now', baselineId: 'b4', status: 'Active', onCurrentPlan: true }] };
    answers[`${P}/coordination/campaigns/c/packages`] = [{ id: 'cart', status: 'Proposed', onCurrentPlan: false }, { id: 'menu', status: 'Proposed', onCurrentPlan: true }];
    expect((await loadStoppedWork(P)).packages.map((entry) => entry.work.id)).toEqual(['cart']);
    expect(apiFetch.mock.calls.some(([path]) => String(path).includes('/campaigns/now/'))).toBe(false);
  });

  it('names versions from before there were minor ones', () => {
    expect([versionName('1.2', 5), versionName(undefined, 3), versionName(null, null)]).toEqual(['1.2', '3.0', '?']);
  });
});
