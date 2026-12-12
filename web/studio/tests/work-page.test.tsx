import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { resetCatalogueCache } from '../src/lib/catalogue';
import { describeItem } from '../src/lib/knowledgeStatus';
import type { WorkItem } from '../src/lib/types';
import { criteriaOf, gistOf } from '../src/lib/workBasis';
import { describeWork, durationWords, whenWords, workHistory, type WorkTransition } from '../src/lib/workStatus';
import { ApprovalSettingsPanel } from '../src/components/ApprovalSettingsPanel';
import { WorkProposalsPanel } from '../src/components/WorkProposalsPanel';
import { WorkPage } from '../src/pages/WorkPage';

const apiFetch = vi.hoisted(() => vi.fn());
vi.mock('../src/lib/api', async (original) => ({ ...(await original<typeof import('../src/lib/api')>()), apiFetch }));
vi.mock('../src/auth/AuthContext', () => ({ useAuth: () => ({ principalId: 'me' }) }));
const workspace = vi.hoisted(() => ({ current: {} as Record<string, unknown> }));
vi.mock('../src/workspace/WorkspaceContext', () => ({ useWorkspace: () => workspace.current }));

const names: Record<string, string> = { me: 'You', bot: 'Builder (agent)', ann: 'Ann' };
const nameOf = (id?: string | null) => names[id ?? ''] ?? 'Someone';
const work = (over: Partial<WorkItem> = {}): WorkItem => ({
  id: 'w1', key: 'W-01', title: 'Place an order', plannedState: 'Planned', reportedState: 'NotStarted', verificationState: 'Unverified', approvalState: 'Pending', version: 3, dependsOn: [], ...over,
});
const built = work({ reportedState: 'Completed', reportedBy: 'bot' });
const say = (item: WorkItem, over: Partial<Parameters<typeof describeWork>[1]> = {}) =>
  describeWork(item, { items: [item], nameOf, me: 'me', otherReviewers: 1, now: new Date('2026-12-07T10:00:00'), ...over });

describe('where a piece of work stands, in words', () => {
  it('says what it waits for, and when nothing is in the way', () => {
    const first = work({ id: 'w0', title: 'Store orders' });
    const second = work({ dependsOn: ['w0'] });
    expect(say(second, { items: [first, second] })).toMatchObject({ group: 'waiting', short: 'Waits for Store orders' });
    expect(say(second, { items: [{ ...first, reportedState: 'Completed' }, second] })).toMatchObject({ group: 'ready', next: null });
    expect(say(work({ plannedState: 'Cancelled' })).group).toBe('cancelled');
  });

  it('names who is building it and until when, and asks a person when it stands still', () => {
    const claim = { state: 'Held' as const, holderId: 'bot', expectedFinishBy: '2026-12-07T14:30:00', reclaimCount: 0 };
    const busy = work({ reportedState: 'InProgress', reportedBy: 'bot', claim });
    expect(say(busy).group).toBe('progress');
    expect(say(busy).explain).toMatch(/^Builder \(agent\) is building it and promised to finish today at /);
    expect(say({ ...busy, claim: { ...claim, state: 'Overdue', overdueMinutes: 20 } }).short).toBe('Builder (agent), 20 minutes late');
    expect(say({ ...busy, claim: { ...claim, state: 'NeedsAttention' } })).toMatchObject({ group: 'person', next: 'release' });
  });

  it('asks for a check, then for somebody else to approve', () => {
    expect(say(built)).toMatchObject({ group: 'person', next: 'check', short: 'Finished, needs checking' });
    const checked = { ...built, verificationState: 'Verified', verifiedBy: 'ann' };
    expect(say(checked)).toMatchObject({ next: 'approve' });
    expect(say(checked).explain).toBe('Builder (agent) built it and Ann checked it. Approve it if you agree.');
    expect(say({ ...checked, approvalState: 'Approved', approvedBy: 'me' })).toMatchObject({ group: 'done', next: null });
    expect(say({ ...checked, approvalState: 'Rejected', approvedBy: 'ann' })).toMatchObject({ next: 'sendBack' });
  });

  it('explains why the person who checked it cannot approve it, and what helps when they are alone', () => {
    const mine = { ...built, verificationState: 'Verified', verifiedBy: 'me' };
    expect(say(mine)).toMatchObject({ next: null });
    expect(say(mine).explain).toBe('You checked it, so someone else has to approve it.');
    expect(say(mine, { otherReviewers: 0 }).explain).toContain('Nobody else in this workspace can do that yet');
    expect(say({ ...built, reportedBy: 'me' }).explain).toContain('You reported it finished');
  });

  it('lets the person who checked it approve it where the project allows that, but never the one who built it', () => {
    const mine = { ...built, verificationState: 'Verified', verifiedBy: 'me' };
    expect(say(mine)).toMatchObject({ next: null, needsSecondPerson: true });
    expect(say(mine, { soloApproval: true })).toMatchObject({ next: 'approve' });
    expect(say({ ...mine, reportedBy: 'me' }, { soloApproval: true })).toMatchObject({ next: null, needsSecondPerson: false });
    expect(say({ ...mine, approvalState: 'Approved', approvedBy: 'me' }).explain).toBe('Builder (agent) built it. You checked and approved it.');
    expect(say({ ...mine, verifiedBy: 'ann', approvalState: 'Approved', approvedBy: 'me' }).explain).toBe('Builder (agent) built it. Ann checked it and you approved it.');
  });

  it('says times the way people do', () => {
    const now = new Date('2026-12-07T10:00:00');
    expect(whenWords('2026-12-08T09:00:00', now)).toMatch(/^tomorrow at /);
    expect(whenWords(null, now)).toBeNull();
    expect([durationWords(1), durationWords(90), durationWords(60 * 72)]).toEqual(['1 minute', '2 hours', '3 days']);
  });

  it('tells the history as what people did, not as every field that changed', () => {
    const change = (version: number, dimension: string, fromState: string, toState: string, actorId: string, reason = ''): WorkTransition =>
      ({ id: `t${version}`, version, dimension, fromState, toState, actorId, reason, recordedAt: '2026-12-07T10:00:00Z' });
    const told = workHistory(
      [
        change(2, 'Reported', 'NotStarted', 'InProgress', 'old', 'Claimed through claim_next_ready_work_item. Estimated 30-180 minutes.'),
        change(3, 'Reported', 'InProgress', 'InProgress', 'bot', 'Taken over (previous holder 11111111-2222-3333-4444-555555555555); takeover 1.'),
        change(4, 'Reported', 'InProgress', 'Completed', 'bot', 'All tests pass'),
        change(5, 'Verification', 'Unverified', 'Verified', 'ann', 'Tried it'),
        change(6, 'Reported', 'Completed', 'InProgress', 'me', 'Sundays are missing'),
        change(7, 'Verification', 'Verified', 'Unverified', 'me', 'Execution report changed; verification invalidated.'),
        change(8, 'Reported', 'InProgress', 'NotStarted', 'me', 'Sundays are missing'),
      ],
      nameOf,
    );
    expect(told.map((event) => `${event.who} ${event.what}`)).toEqual([
      'You sent it back', 'Ann checked it', 'Builder (agent) finished it', 'Builder (agent) took it over', 'Someone started on it',
    ]);
    expect(told[0].reason).toBe('Sundays are missing');
    // Tool names and ids are for agents.
    expect(told[3].reason).toBe('Taken over; takeover 1.');
    expect(told[4].reason).toBe('Expects to need 30 minutes to 3 hours.');
  });

  it('finds what a design item asks for, however its type writes it down', () => {
    expect(criteriaOf({ acceptanceCriteria: [{ id: 'AC-1', statement: 'A buyer can pay.' }, { given: 'a full day', when: 'I order', then: 'I see another date' }] })).toEqual([
      'A buyer can pay.', 'Given a full day, when I order, then I see another date',
    ]);
    expect(criteriaOf({ acceptance: 'It works.' })).toEqual(['It works.']);
    expect(criteriaOf({})).toEqual([]);
    expect(gistOf({ purpose: 'Shows orders.' })).toBe('Shows orders.');
  });

  it('says where a design item stands in one sentence', () => {
    const item = { state: 'Approved', reviewState: 'Reviewed', verificationState: 'Unverified', currentRevisionId: 'r1' };
    expect(describeItem(item).text).toBe('Approved');
    expect(describeItem({ ...item, reviewState: 'Pending' }).text).toContain('Changed since it was approved');
    expect(describeItem({ ...item, state: 'Proposed', reviewState: 'Pending' }).text).toBe('Waiting for a decision');
  });
});

describe('the Work page', () => {
  const refresh = vi.fn(async () => undefined);
  const refreshProjects = vi.fn(async () => []);
  function open(workItems: WorkItem[], at = '/work', soloApproval = false) {
    workspace.current = {
      tenantId: 't1', project: { id: 'p1', name: 'Cakes', soloApproval }, refreshProjects, live: true, busy: false, refresh, workItems, setWorkItems: vi.fn(),
      run: async (action: () => Promise<unknown>) => action().catch(() => undefined),
      milestones: [{ id: 'm1', key: 'M1', title: 'First release', state: 'Planned' }],
      members: [{ id: 'x', principalId: 'me', role: 'Owner', status: 'Active' }, { id: 'y', principalId: 'ann', role: 'Admin', status: 'Active' }],
      channels: [], knowledge: [{ id: 'k1', key: 'K-02', title: 'Place order', typeId: 'requirements.functional', currentRevisionId: 'r2' }],
      outline: { nodes: [], proposals: [], links: [{ id: 'l1', workItemId: 'w1', knowledgeItemId: 'k1', revisionId: 'r1' }] },
    };
    render(<MemoryRouter initialEntries={[at]}><WorkPage /></MemoryRouter>);
  }

  beforeEach(() => {
    resetCatalogueCache();
    refresh.mockClear();
    apiFetch.mockImplementation((path: string) => {
      if (path.endsWith('/agents')) return Promise.resolve([{ id: 'bot', email: 'b1@x.test', alias: 'Builder' }]);
      if (path.endsWith('/revisions')) return Promise.resolve([{ id: 'r1', content: JSON.stringify({ description: 'A customer can order.', acceptanceCriteria: [{ id: 'AC-1', statement: 'A buyer can pay.' }] }) }]);
      if (path.endsWith('/transitions')) return Promise.resolve([{ id: 't', version: 2, dimension: 'Reported', fromState: 'InProgress', toState: 'Completed', actorId: 'bot', reason: 'All tests pass', recordedAt: '2026-12-07T10:00:00Z' }]);
      if (path.endsWith('-proposals') || path === '/schemas/templates') return Promise.resolve([]);
      return Promise.resolve({});
    });
  });
  afterEach(() => {
    cleanup();
    apiFetch.mockReset();
  });

  it('starts with what needs a person and explains it without a single code', async () => {
    open([work({ id: 'w2', title: 'List orders', milestoneId: 'm1' }), built]);

    const list = screen.getByRole('navigation', { name: 'Work' });
    expect(within(list).getAllByRole('heading').map((heading) => heading.textContent)).toEqual(['Needs a person (1)', 'Ready to start (1)']);
    expect(screen.getByText('0 of 2 done.')).toBeTruthy();
    const page = screen.getByRole('article');
    expect(within(page).getByRole('heading', { name: 'Place an order' })).toBeTruthy();
    expect(await within(page).findByText('Builder (agent) says it is finished. Check that it does what it should.')).toBeTruthy();
    expect(await within(page).findByText('A buyer can pay.')).toBeTruthy();
    expect(within(page).getByText(/changed after the work was planned/)).toBeTruthy();
    expect(await within(page).findByText('All tests pass')).toBeTruthy();
    expect(page.textContent).not.toMatch(/NotStarted|InProgress|Unverified|Pending|Completed/);
  });

  it('says when what the work builds has no criteria to check it against', async () => {
    const answer = apiFetch.getMockImplementation()!;
    apiFetch.mockImplementation((path: string, ...rest: unknown[]) => path.endsWith('/revisions')
      ? Promise.resolve([{ id: 'r1', content: JSON.stringify({ description: 'A customer can order.', acceptanceCriteria: [] }) }])
      : answer(path, ...rest));
    open([built]);
    expect(await within(screen.getByRole('article')).findByText(/No criteria\. Ask the design agent/)).toBeTruthy();
  });

  it('checks finished work or sends it back, with the words that belong to it', async () => {
    open([built]);
    const right = screen.getByRole('button', { name: 'It is right' }) as HTMLButtonElement;
    expect(right.disabled).toBe(true);
    fireEvent.change(screen.getByLabelText(/What did you look at/), { target: { value: 'Ordered twice' } });
    fireEvent.click(right);
    await waitFor(() => expect(refresh).toHaveBeenCalledTimes(1));
    expect(apiFetch).toHaveBeenCalledWith('/tenants/t1/projects/p1/work-items/w1/verify', { method: 'POST', body: JSON.stringify({ reason: 'Ordered twice', expectedVersion: 3 }) });

    fireEvent.change(screen.getByLabelText(/What did you look at/), { target: { value: 'Sundays are missing' } });
    fireEvent.click(screen.getByRole('button', { name: 'Send it back' }));
    await waitFor(() => expect(refresh).toHaveBeenCalledTimes(2));
    expect(apiFetch).toHaveBeenCalledWith('/tenants/t1/projects/p1/work-items/w1/send-back', { method: 'POST', body: JSON.stringify({ reason: 'Sundays are missing', expectedVersion: 3 }) });
  });

  it('makes checking and approving one decision for somebody who may do both', async () => {
    apiFetch.mockImplementation((path: string) => Promise.resolve(
      path.endsWith('/verify') ? { item: { ...built, version: 4 } } : path.endsWith('/approve') ? { item: { ...built, version: 5 } } : [],
    ));
    open([built], '/work', true);
    fireEvent.change(screen.getByLabelText(/What did you look at/), { target: { value: 'Ordered twice' } });
    fireEvent.click(screen.getByRole('button', { name: 'It is right, approve it' }));

    await waitFor(() => expect(refresh).toHaveBeenCalled());
    const sent = apiFetch.mock.calls.filter(([, init]) => init?.method === 'POST').map(([path, init]) => [path.split('/').pop(), JSON.parse(init.body)]);
    expect(sent).toEqual([
      ['verify', { reason: 'Ordered twice', expectedVersion: 3 }],
      ['approve', { reason: 'Ordered twice', expectedVersion: 4 }],
    ]);
  });

  it('shows the way out to somebody who works alone, and lets an Owner take it', async () => {
    open([{ ...built, verificationState: 'Verified', verifiedBy: 'me' }]);
    expect(screen.getByRole('link', { name: 'let one person do both' }).getAttribute('href')).toBe('/settings#approval');
    cleanup();

    (workspace.current.members as unknown[]).pop();
    render(<MemoryRouter initialEntries={['/settings#approval']}><ApprovalSettingsPanel /></MemoryRouter>);
    expect(screen.getByText(/nothing can be finished/)).toBeTruthy();
    fireEvent.click(screen.getByRole('radio', { name: /One person may do both/ }));
    await waitFor(() => expect(refreshProjects).toHaveBeenCalled());
    expect(apiFetch).toHaveBeenCalledWith('/tenants/t1/projects/p1/solo-approval', { method: 'PUT', body: JSON.stringify({ allowed: true }) });
  });

  it('opens the work a link asks for, and shows one milestone at a time', () => {
    open([work({ id: 'w2', title: 'List orders', milestoneId: 'm1' }), built], '/work?item=w2');
    expect(screen.getByRole('article').textContent).toContain('part of First release');

    fireEvent.click(screen.getByRole('button', { name: /No milestone/ }));
    expect(within(screen.getByRole('navigation', { name: 'Work' })).queryByText('List orders')).toBeNull();
    expect(within(screen.getByRole('article')).getByRole('heading', { name: 'Place an order' })).toBeTruthy();
  });
});

describe('work an agent proposed', () => {
  const refresh = vi.fn(async () => undefined);
  const proposal = {
    id: 'p1', knowledgeItemId: 'k1', revisionId: 'r1', key: 'W-9', title: 'Save a favourite',
    description: 'A customer can save a cake.', dependsOnWorkItemIds: ['w1'] as string[], status: 'Proposed', proposedBy: 'bot',
  };

  function open(over: Record<string, unknown> = {}, proposals: unknown = [proposal]) {
    workspace.current = {
      tenantId: 't1', project: { id: 'proj', name: 'Cakes' }, live: true, busy: false, refresh, workItems: [work()],
      knowledge: [{ id: 'k1', key: 'K-02', title: 'Place order', currentRevisionId: 'r1', reviewState: 'Reviewed' }],
      run: async (action: () => Promise<unknown>) => action(),
      ...over,
    };
    apiFetch.mockImplementation((path: string, init?: { method?: string }) => {
      if (!init?.method && String(path).endsWith('/work-proposals')) return Promise.resolve(proposals);
      return Promise.resolve({ workItemId: 'new-work' });
    });
    render(<WorkProposalsPanel />);
  }

  beforeEach(() => {
    refresh.mockClear();
    apiFetch.mockReset();
  });
  afterEach(cleanup);

  it('creates the work a person accepts and rejects the one they refuse', async () => {
    open();
    expect(await screen.findByRole('heading', { name: 'Work proposed by agents (1)' })).toBeTruthy();
    expect(screen.getByText(/Delivers K-02 · Place order · waits for W-01/)).toBeTruthy();
    fireEvent.change(screen.getByLabelText(/Reason/), { target: { value: 'Small enough' } });
    fireEvent.click(screen.getByRole('button', { name: 'Create work item' }));
    await waitFor(() => expect(refresh).toHaveBeenCalled());
    expect(apiFetch).toHaveBeenCalledWith('/tenants/t1/projects/proj/plan/work-proposals/p1/decide', {
      method: 'POST', body: JSON.stringify({ accept: true, note: 'Small enough' }),
    });

    cleanup();
    refresh.mockClear();
    open({}, [{ ...proposal, id: 'p2', key: 'W-10', title: 'Show the menu', dependsOnWorkItemIds: [] }]);
    expect(await screen.findByText(/no dependencies, claimable immediately/)).toBeTruthy();
    fireEvent.change(screen.getByLabelText(/Reason/), { target: { value: 'Too big' } });
    fireEvent.click(screen.getByRole('button', { name: 'Reject' }));
    await waitFor(() => expect(apiFetch).toHaveBeenCalledWith('/tenants/t1/projects/proj/plan/work-proposals/p2/decide', {
      method: 'POST', body: JSON.stringify({ accept: false, note: 'Too big' }),
    }));
    expect(refresh).not.toHaveBeenCalled();
  });

  it('lets a revised requirement be rejected only', async () => {
    open({ knowledge: [{ id: 'k1', key: 'K-02', title: 'Place order', currentRevisionId: 'r2', reviewState: 'Reviewed' }] });
    expect(await screen.findByText(/can only be rejected/)).toBeTruthy();
    expect((screen.getByRole('button', { name: 'Create work item' }) as HTMLButtonElement).disabled).toBe(true);
    fireEvent.click(screen.getByRole('button', { name: 'Reject' }));
    await waitFor(() => expect(apiFetch).toHaveBeenCalledWith(
      '/tenants/t1/projects/proj/plan/work-proposals/p1/decide',
      { method: 'POST', body: JSON.stringify({ accept: false, note: null }) },
    ));
  });

  it('says when the proposals could not be loaded', async () => {
    workspace.current = {
      tenantId: 't1', project: { id: 'proj', name: 'Cakes' }, live: true, busy: false, refresh,
      workItems: [], knowledge: [], run: async (action: () => Promise<unknown>) => action(),
    };
    apiFetch.mockRejectedValue(new Error('offline'));
    render(<WorkProposalsPanel />);
    expect(await screen.findByRole('alert')).toBeTruthy();
  });
});
