import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { WorkRelationBoard } from '../src/components/work/WorkRelationBoard';
import type { KnowledgeItem, Milestone, WorkItem } from '../src/lib/types';
import { pinPath, waitPath } from '../src/lib/workLines';

const apiFetch = vi.hoisted(() => vi.fn());
vi.mock('../src/lib/api', async (original) => ({ ...(await original<typeof import('../src/lib/api')>()), apiFetch }));
const workspace = vi.hoisted(() => ({ current: {} as Record<string, unknown> }));
vi.mock('../src/workspace/WorkspaceContext', () => ({ useWorkspace: () => workspace.current }));

const knowledge = (over: Partial<KnowledgeItem> & Pick<KnowledgeItem, 'id' | 'key' | 'title'>): KnowledgeItem => ({
  state: 'Approved',
  reviewState: 'Reviewed',
  verificationState: 'Unverified',
  typeId: 'plan.requirement',
  schemaVersion: '1.0',
  currentRevisionNumber: 1,
  currentRevisionId: `${over.id}-r`,
  ...over,
});

const work = (over: Partial<WorkItem> & Pick<WorkItem, 'id' | 'key'>): WorkItem => ({
  title: over.key,
  plannedState: 'Planned',
  reportedState: 'NotStarted',
  verificationState: 'Unverified',
  approvalState: 'Pending',
  version: 2,
  ...over,
});

const milestone = (id: string, key: string, title: string): Milestone => ({ id, key, title, state: 'Planned' });

describe('relation board', () => {
  const refresh = vi.fn(async () => undefined);

  function open() {
    workspace.current = {
      tenantId: 't1',
      project: { id: 'p1', name: 'Plan Map Sample' },
      live: true,
      busy: false,
      refresh,
      run: async (action: () => Promise<unknown>) => action(),
      setMilestones: vi.fn(),
      milestones: [milestone('m1', 'M1', 'Take payment'), milestone('m2', 'M2', 'Give the receipt')],
      workItems: [
        work({ id: 'a', key: 'W-01', title: 'Charge the card', milestoneId: 'm1' }),
        work({ id: 'b', key: 'W-02', title: 'Store the payment', milestoneId: 'm1', dependsOn: ['a'] }),
        work({ id: 'c', key: 'W-03', title: 'Show the receipt', milestoneId: 'm2', dependsOn: ['b'] }),
        work({ id: 'd', key: 'W-04', title: 'Note the support steps' }),
      ],
      knowledge: [
        knowledge({ id: 'k2', key: 'K-02', title: 'Charge the card' }),
        knowledge({ id: 'k4', key: 'K-04', title: 'Store the payment' }),
      ],
      outline: {
        nodes: [
          { itemId: 'k2', rootItemId: 'k1', parentItemId: 'k1', position: 0 },
          { itemId: 'k4', rootItemId: 'k1', parentItemId: 'k1', position: 1 },
        ],
        links: [{ id: 'pin', workItemId: 'a', knowledgeItemId: 'k2', revisionId: 'k2-r' }],
        proposals: [],
      },
    };
    apiFetch.mockResolvedValue(undefined);
    render(<WorkRelationBoard onOpen={vi.fn()} />);
  }

  afterEach(() => {
    cleanup();
    refresh.mockClear();
    apiFetch.mockReset();
  });

  it('shows each work item in its milestone, with waits and pins', () => {
    open();
    const board = screen.getByRole('region', { name: 'Relation board' });
    expect(board.textContent).toContain('M1 · Take payment');
    expect(board.textContent).toContain('M2 · Give the receipt');
    expect(board.textContent).toContain('Outside a milestone');
    const store = screen.getByRole('button', { name: /W-02 · work item/ });
    expect(store.textContent).toContain('waits for W-01');
    expect(screen.getByRole('button', { name: /W-01 · work item/ }).textContent).toContain('pinned to K-02');
    expect(screen.getByRole('button', { name: /W-04 · work item/ }).textContent).toContain('no knowledge pin');
  });

  it('draws a line for every wait, and for the pins of the card somebody points at', () => {
    open();
    const said = () => screen.getByRole('img').getAttribute('aria-label');
    expect(said()).toBe('W-02 waits for W-01. W-03 waits for W-02');
    const charge = screen.getByRole('button', { name: /W-01 · work item/ });
    fireEvent.mouseEnter(charge);
    expect(said()).toBe('W-02 waits for W-01. W-03 waits for W-02. W-01 builds K-02');
    fireEvent.mouseLeave(charge);
    expect(said()).toBe('W-02 waits for W-01. W-03 waits for W-02');
  });

  it('runs lines from side to side, and beside a column when both cards are in it', () => {
    const box = (left: number, top: number) => ({ left, right: left + 100, top, bottom: top + 50 });
    const ends = (d: string) => d.match(/-?[\d.]+/g)!.map(Number);
    const across = ends(waitPath(box(0, 0), box(200, 100)));
    expect([across.slice(0, 2), across.slice(-2)]).toEqual([[100, 31], [200, 118]]);
    const back = ends(waitPath(box(200, 100), box(0, 0)));
    expect([back.slice(0, 2), back.slice(-2)]).toEqual([[200, 131], [100, 18]]);
    const down = ends(waitPath(box(0, 0), box(0, 100), 1));
    expect([down[0], down.at(-2), down[2] > 100]).toEqual([100, 100, true]);
    const up = ends(pinPath(box(0, 200), box(300, 0)));
    expect([up.slice(0, 2), up.slice(-2)]).toEqual([[50, 200], [350, 50]]);
  });

  it('places a work item in a milestone, makes one wait, and pins knowledge', async () => {
    open();
    fireEvent.click(screen.getByRole('button', { name: /W-04 · work item/ }));
    fireEvent.click(screen.getAllByRole('button', { name: 'Place W-04 here' })[0]);
    await waitFor(() => expect(refresh).toHaveBeenCalledTimes(1));
    expect(apiFetch).toHaveBeenCalledWith('/tenants/t1/projects/p1/work-items/d/milestone', {
      method: 'POST',
      body: JSON.stringify({ milestoneId: 'm1', reason: 'Placed on the relation board.', expectedVersion: 2 }),
    });

    fireEvent.click(screen.getByRole('button', { name: 'This waits for' }));
    fireEvent.click(screen.getByRole('button', { name: /W-04 · work item/ }));
    fireEvent.click(screen.getByRole('button', { name: /W-01 · work item/ }));
    await waitFor(() => expect(refresh).toHaveBeenCalledTimes(2));
    expect(apiFetch).toHaveBeenCalledWith('/tenants/t1/projects/p1/work-items/d/dependencies', {
      method: 'POST',
      body: JSON.stringify({ dependsOnId: 'a' }),
    });

    fireEvent.click(screen.getByRole('button', { name: 'Pin knowledge' }));
    fireEvent.click(screen.getByRole('button', { name: /W-02 · work item/ }));
    fireEvent.click(screen.getByRole('button', { name: /K-04 · Store the payment/ }));
    await waitFor(() => expect(refresh).toHaveBeenCalledTimes(3));
    expect(apiFetch).toHaveBeenCalledWith('/tenants/t1/projects/p1/plan/work-links', {
      method: 'POST',
      body: JSON.stringify({ workItemId: 'b', knowledgeItemId: 'k4', revisionId: 'k4-r' }),
    });
  });

  it('pins several knowledge items to one work item and leaves the earlier pin', async () => {
    open();
    fireEvent.click(screen.getByRole('button', { name: 'Pin knowledge' }));
    fireEvent.click(screen.getByRole('button', { name: /W-01 · work item/ }));
    expect(screen.getByRole('button', { name: /K-02 · Charge the card/ }).textContent).toContain('Requirements');
    expect(screen.getByRole('button', { name: /K-02 · Charge the card/ }).getAttribute('aria-pressed')).toBe('true');

    fireEvent.click(screen.getByRole('button', { name: /K-04 · Store the payment/ }));
    await waitFor(() => expect(refresh).toHaveBeenCalledTimes(1));
    expect(apiFetch).toHaveBeenCalledTimes(1);
    expect(apiFetch).toHaveBeenCalledWith('/tenants/t1/projects/p1/plan/work-links', {
      method: 'POST',
      body: JSON.stringify({ workItemId: 'a', knowledgeItemId: 'k4', revisionId: 'k4-r' }),
    });
  });

  it('creates a milestone and a work item from the board', async () => {
    open();
    fireEvent.click(screen.getByRole('button', { name: 'New milestone' }));
    fireEvent.change(screen.getByPlaceholderText('First release customers can use'), { target: { value: 'Ship it' } });
    fireEvent.change(screen.getByPlaceholderText('M1'), { target: { value: 'M3' } });
    apiFetch.mockResolvedValueOnce({ id: 'm3', key: 'M3', title: 'Ship it', state: 'Planned' });
    fireEvent.click(screen.getByRole('button', { name: 'Add this milestone' }));
    await waitFor(() => expect(apiFetch).toHaveBeenCalledWith('/tenants/t1/projects/p1/milestones', {
      method: 'POST',
      body: JSON.stringify({ key: 'M3', title: 'Ship it', dueAt: null }),
    }));

    fireEvent.click(screen.getAllByRole('button', { name: 'New work item here' })[0]);
    fireEvent.change(screen.getByPlaceholderText('Build placing an order'), { target: { value: 'Send the receipt' } });
    fireEvent.change(screen.getByRole('textbox', { name: /What exactly is delivered/ }), { target: { value: 'The customer can read it.' } });
    fireEvent.change(screen.getByPlaceholderText('W-04'), { target: { value: 'W-05' } });
    apiFetch.mockResolvedValueOnce({ id: 'e', key: 'W-05', title: 'Send the receipt' });
    fireEvent.click(screen.getByRole('button', { name: 'Add this work' }));
    await waitFor(() => expect(apiFetch).toHaveBeenCalledWith('/tenants/t1/projects/p1/work-items', expect.objectContaining({ method: 'POST' })));
    const body = JSON.parse(String((apiFetch.mock.calls.at(-1)?.[1] as { body?: string } | undefined)?.body));
    expect(body).toMatchObject({ key: 'W-05', title: 'Send the receipt', milestoneId: 'm1' });
  });
});
