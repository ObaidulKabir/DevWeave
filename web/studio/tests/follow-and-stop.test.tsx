import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { WaitingList } from '../src/components/areas/WaitingList';
import { HistoryList } from '../src/components/HistoryList';
import { Shell } from '../src/components/Shell';
import { agentPresenceWords, presenceOf } from '../src/lib/presence';
import { WaitingProvider } from '../src/lib/waiting';
import { AgentsPage } from '../src/pages/AgentsPage';
import { CoordinationPage } from '../src/pages/CoordinationPage';
import { PlanOutlinePage } from '../src/pages/PlanOutlinePage';

const apiFetch = vi.hoisted(() => vi.fn());
const workspace = vi.hoisted(() => ({ current: {} as Record<string, unknown> }));

vi.mock('../src/lib/api', () => ({
  apiFetch,
  ApiError: class extends Error {},
  describeFailure: (error: Error) => error.message,
  publicApiOrigin: () => 'https://devweave.example',
}));
vi.mock('../src/auth/AuthContext', () => ({ useAuth: () => ({ principalId: 'me', logout: () => undefined, source: 'login' }) }));
vi.mock('../src/workspace/WorkspaceContext', () => ({ useWorkspace: () => workspace.current }));

const P = '/tenants/t1/projects/p1';
let answers: Record<string, unknown>;
const posts = () => apiFetch.mock.calls.filter(([, init]) => init?.method === 'POST').map(([path, init]) => [path, init.body ? JSON.parse(String(init.body)) : undefined]);
const show = (page: React.ReactNode) => render(<MemoryRouter>{page}</MemoryRouter>);

beforeEach(() => {
  answers = {};
  apiFetch.mockReset();
  apiFetch.mockImplementation((path: string, init?: RequestInit) => {
    if (init?.method === 'POST') return Promise.resolve({ id: 'done' });
    return path in answers ? Promise.resolve(answers[path]) : Promise.resolve([]);
  });
  workspace.current = {
    tenantId: 't1', project: { id: 'p1', name: 'Cakes', key: 'cakes', mayManage: true }, projects: [{ id: 'p1', name: 'Cakes', key: 'cakes' }], live: true, connection: 'online', busy: false,
    members: [], runtimes: [], campaigns: [], channels: [], knowledge: [], workItems: [], evidence: [], outline: { nodes: [], links: [], proposals: [] }, managesWorkspace: true, workspaceRole: 'Owner',
    run: async (work: () => Promise<unknown>) => work(), refresh: vi.fn(async () => undefined), setCampaigns: vi.fn(), setProjectId: vi.fn(), setWorkItems: vi.fn(), setKnowledge: vi.fn(), setEvidence: vi.fn(),
  };
});
afterEach(() => cleanup());

describe('stopping', () => {
  const campaign = (status: string, id = 'k1') => ({ id, objective: `Build ${id}`, executionMode: 'Mediated', status, baselineId: 'b', createdAt: '2026-12-02T10:00:00Z', pins: [] });

  it('stops a running campaign with the reason a person gives', async () => {
    workspace.current.campaigns = [campaign('Active')];
    show(<CoordinationPage />);
    fireEvent.click(await screen.findByRole('button', { name: 'Stop' }));
    const dialog = within(screen.getByRole('dialog'));
    const confirm = dialog.getByRole('button', { name: 'Stop campaign' }) as HTMLButtonElement;
    expect([confirm.disabled, (dialog.getByRole('button', { name: 'Cancel' }) as HTMLButtonElement).disabled]).toEqual([true, false]);
    fireEvent.change(dialog.getByLabelText('Why'), { target: { value: ' The payment rules change. ' } });
    fireEvent.click(confirm);
    await waitFor(() => expect(posts()).toHaveLength(1));
    expect(posts()[0]).toEqual([`${P}/coordination/campaigns/k1/transition`, expect.objectContaining({ targetState: 'Suspended', reason: 'The payment rules change.' })]);
    await waitFor(() => expect(screen.queryByRole('dialog')).toBeNull());
  });

  it('starts a stopped campaign again only while its plan is the current one', async () => {
    workspace.current.campaigns = [campaign('Suspended', 'current'), campaign('Suspended', 'old')];
    answers[`${P}/coordination/plan-status`] = { currentPlanVersion: 2, campaigns: [{ id: 'current', onCurrentPlan: true, status: 'Suspended' }, { id: 'old', onCurrentPlan: false, status: 'Suspended' }] };
    show(<CoordinationPage />);
    expect((await screen.findByRole('link', { name: 'Decide what happens to its work' })).getAttribute('href')).toBe('/plan-versions');
    expect(screen.getAllByRole('button', { name: 'Start again' })).toHaveLength(1);
  });

  it('offers neither to somebody who may not decide', async () => {
    workspace.current.campaigns = [campaign('Active')];
    (workspace.current.project as { mayManage: boolean }).mayManage = false;
    show(<CoordinationPage />);
    expect(await screen.findByText('An Owner or Admin starts and stops campaigns.')).toBeTruthy();
    expect(screen.queryByRole('button', { name: /Stop|Start/ })).toBeNull();
  });

  it('stops an agent, shows why, and lets it work again', async () => {
    const agent = { id: 'a1', email: 'builder@cakes.test', alias: 'Builder', isActive: true };
    answers['/tenants/t1/agents'] = [agent];
    answers['/tenants/t1/agents/a1/credentials'] = [{ id: 'c1', label: 'laptop', status: 'Active', createdAt: '2026-12-01T10:00:00Z' }];
    answers['/tenants/t1/agents/a1/grants'] = [{ id: 'g1', projectId: 'p1', capability: 'ExecuteWorkflow', status: 'Approved', classificationCeiling: 'Internal', grantedAt: '2026-12-01T10:00:00Z' }];
    workspace.current.runtimes = [{ id: 'r1', principalId: 'a1', runtimeClass: 'laptop', status: 'Connected', lastHeartbeatAt: new Date().toISOString() }];
    show(<AgentsPage />);

    expect(await screen.findByText(/· Online$/)).toBeTruthy();
    fireEvent.click(screen.getByRole('button', { name: 'Stop Builder' }));
    const dialog = within(screen.getByRole('dialog'));
    fireEvent.change(dialog.getByLabelText('Why'), { target: { value: 'It loops.' } });
    answers[`${P}/coordination/stops`] = [{ id: 's1', agentId: 'a1', reason: 'It loops.', stoppedBy: 'me', stoppedAt: new Date().toISOString() }];
    fireEvent.click(dialog.getByRole('button', { name: 'Stop agent' }));

    expect(await screen.findByText(/· Stopped$/)).toBeTruthy();
    expect(screen.getByText(/^It loops\. Stopped today/)).toBeTruthy();
    fireEvent.click(screen.getByRole('button', { name: 'Let it work again' }));
    await waitFor(() => expect(posts()).toEqual([
      [`${P}/coordination/stops`, { agentId: 'a1', reason: 'It loops.' }],
      [`${P}/coordination/stops/s1/lift`, undefined],
    ]));
  });

  it('says that an agent without a working key is not online', async () => {
    answers['/tenants/t1/agents'] = [{ id: 'a1', email: 'builder@cakes.test', isActive: true }];
    answers['/tenants/t1/agents/a1/credentials'] = [{ id: 'c1', label: 'laptop', status: 'Revoked', createdAt: '2026-12-01T10:00:00Z' }];
    answers['/tenants/t1/agents/a1/grants'] = [{ id: 'g1', projectId: 'p1', capability: 'ExecuteWorkflow', status: 'Approved', classificationCeiling: 'Internal', grantedAt: '2026-12-01T10:00:00Z' }];
    workspace.current.runtimes = [{ id: 'r1', principalId: 'a1', runtimeClass: 'laptop', status: 'Connected', lastHeartbeatAt: new Date().toISOString() }];
    show(<AgentsPage />);
    expect(await screen.findByText(/· No working key$/)).toBeTruthy();
  });
});

describe('following along', () => {
  it('counts everything that waits, and nothing twice', async () => {
    answers[`${P}/coordination/campaigns`] = [{ id: 'k1', status: 'Active' }];
    answers[`${P}/plan/`] = { nodes: [], links: [], proposals: [{ id: 'x', key: 'K-08', status: 'Proposed' }] };
    workspace.current.knowledge = [{ id: 'i1', key: 'K-08', state: 'Proposed' }, { id: 'i2', key: 'K-09', state: 'Proposed' }];
    answers[`${P}/coordination/integration-queue`] = [{ id: 'q1', status: 'Queued' }, { id: 'q2', status: 'Accepted' }];
    answers[`${P}/coordination/codebase-targets`] = [{ id: 'c1', state: 'Proposed' }, { id: 'c2', state: 'Accepted' }];
    answers[`${P}/coordination/campaigns/k1/packages`] = [{ id: 'w1', objective: 'Build the cart', status: 'Proposed', workItemIds: [], latestWorkthrough: { kind: 'Blocked', outcome: 'x', blockedReason: 'No access.', recordedAt: '2026-12-02T10:00:00Z' } }];
    answers[`${P}/impact-reports`] = [{ id: 'old', analyzedAt: '2026-12-01T10:00:00Z', findings: [] }, { id: 'new', analyzedAt: '2026-12-02T10:00:00Z', findings: [] }];
    answers[`${P}/impact-reports/new/rebase-decisions`] = [{ id: 'd1', workPackageId: 's1', kind: 'Block', reason: 'Wait.' }];
    answers[`${P}/coordination/plan-status`] = { currentPlanVersion: 2, currentBaselineId: 'b2', campaigns: [{ id: 'k0', baselineId: 'b1', status: 'Suspended', onCurrentPlan: false }, { id: 'kx', status: 'Suspended', onCurrentPlan: true }] };
    answers[`${P}/coordination/campaigns/k0/packages`] = [{ id: 's1', objective: 'Build the menu', status: 'Proposed', workItemIds: [] }, { id: 's2', objective: 'Build the shop', status: 'Proposed', workItemIds: [] }];
    show(<WaitingProvider><WaitingList /></WaitingProvider>);

    // Nobody decided about one of the two stopped pieces yet. The request to integrate belongs to no work that is known.
    const stopped = within(await screen.findByRole('listitem', { name: '1 piece of work the newest plan stopped' }));
    expect([stopped.queryByText('Build the shop') !== null, stopped.queryByText('Build the menu')]).toEqual([true, null]);
    const merging = within(screen.getByRole('listitem', { name: '2 pieces of work on their way to a merge' }));
    expect(merging.getByText('Its agent is stuck: No access.')).toBeTruthy();
    expect(merging.getAllByRole('button', { name: 'Accept…' })).toHaveLength(1);
    expect(screen.getByText('1 repository an agent added')).toBeTruthy();
    expect(within(screen.getByRole('listitem', { name: '1 design item to approve' })).getByRole('link', { name: /K-09/ })).toBeTruthy();
    expect(screen.getByRole('heading', { name: 'Needs you (6)' })).toBeTruthy();
  });

  it('says who did what in words, and hides nothing it has no words for', async () => {
    const entry = (id: string, action: string, more = {}) => ({ id, at: new Date().toISOString(), actorId: 'a', actor: 'Builder', byAgent: true, action, ...more });
    answers[`${P}/history?limit=6`] = [
      entry('1', 'change_set.recorded', { subject: 'Build the cart', detail: 'Commit 4f1c2d3' }),
      entry('2', 'work.stopped.decided', { byAgent: false, actor: 'Jane', subject: 'Post cakes', detail: 'Cancel: We do not: too fragile' }),
      entry('3', 'something.new_here'),
    ];
    show(<HistoryList limit={6} />);
    const rows = (await screen.findAllByRole('listitem')).map((row) => row.textContent);
    expect(rows[0]).toMatch(/^Builder \(agent\) recorded a commit for Build the cartCommit 4f1c2d3today/);
    expect(rows[1]).toMatch(/^Jane decided about stopped work: Post cakesDrop it: We do not: too fragiletoday/);
    expect(rows[2]).toMatch(/^Builder \(agent\) something new here/);
  });

  it('uses the same words for presence everywhere', () => {
    const now = new Date('2026-12-11T12:00:00Z').getTime();
    const runtime = (more = {}) => ({ id: 'r', principalId: 'a', runtimeClass: 'laptop', status: 'Connected', createdAt: '2026-12-11T09:00:00Z', ...more });
    expect([runtime({ lastHeartbeatAt: '2026-12-11T11:58:00Z' }), runtime(), runtime({ status: 'Disconnected' })].map((entry) => presenceOf(entry, now))).toEqual(['online', 'quiet', 'disconnected']);
    expect(agentPresenceWords([runtime(), runtime({ lastHeartbeatAt: '2026-12-11T11:00:00Z' })], now)).toBe('Last seen 1 hour ago');
    expect(agentPresenceWords([runtime({ status: 'Disconnected' })], now)).toBe('Not connected');
  });
});

describe('an item an agent proposed', () => {
  it('is read, approved and added to the plan in one step', async () => {
    workspace.current.outline = { nodes: [{ itemId: 'root', parentItemId: null }], links: [], proposals: [{ id: 'x1', parentItemId: 'root', key: 'K-08', title: 'Gift message', typeId: 'plan.requirement', rationale: 'Customers ask for it.', status: 'Proposed' }] };
    workspace.current.knowledge = [
      { id: 'root', key: 'K-01', title: 'Sell cakes', typeId: 'plan.goal', state: 'Approved', reviewState: 'Reviewed', currentRevisionId: 'r0' },
      { id: 'i8', key: 'K-08', title: 'Gift message', typeId: 'plan.requirement', state: 'Proposed', reviewState: 'Unreviewed', currentRevisionId: 'r8' },
    ];
    answers['/tenants/t1/knowledge/i8/revisions'] = [{ id: 'r8', revisionNumber: 1, content: '{"statement":"A card goes with the cake."}' }];
    show(<PlanOutlinePage />);

    expect(await screen.findByText('A card goes with the cake.')).toBeTruthy();
    fireEvent.change(screen.getByLabelText(/Reason/), { target: { value: 'Yes.' } });
    fireEvent.click(screen.getByRole('button', { name: 'Approve and add to the plan' }));
    await waitFor(() => expect(posts()).toEqual([
      ['/tenants/t1/knowledge/i8/approve', { revisionId: 'r8', comment: 'Yes.' }],
      [`${P}/plan/proposals/x1/decide`, { acceptedItemId: 'i8', note: 'Yes.' }],
    ]));
    expect(await screen.findByText(/part of the plan now/)).toBeTruthy();
  });
});

describe('somebody who may not decide', () => {
  it('sees the proposal and who decides, but no buttons', async () => {
    (workspace.current.project as { mayManage: boolean }).mayManage = false;
    workspace.current.outline = { nodes: [{ itemId: 'root', parentItemId: null }], links: [], proposals: [{ id: 'x1', parentItemId: 'root', key: 'K-08', title: 'Gift message', typeId: 'plan.requirement', rationale: 'Customers ask for it.', status: 'Proposed' }] };
    workspace.current.knowledge = [{ id: 'i8', key: 'K-08', title: 'Gift message', typeId: 'plan.requirement', state: 'Proposed', reviewState: 'Unreviewed', currentRevisionId: 'r8' }];
    answers['/tenants/t1/knowledge/i8/revisions'] = [{ id: 'r8', revisionNumber: 1, content: '{"statement":"A card goes with the cake."}' }];
    show(<PlanOutlinePage />);
    expect(await screen.findByText('A card goes with the cake.')).toBeTruthy();
    expect(screen.getByText('An Owner or Admin decides this.')).toBeTruthy();
    expect(screen.queryByRole('button', { name: /Approve|Reject/ })).toBeNull();
  });
});

describe('the menu', () => {
  it('opens on a phone, closes with Escape, and leaves out what a member cannot open', () => {
    workspace.current.managesWorkspace = false;
    show(<Shell />);
    const open = screen.getByRole('button', { name: 'Menu' });
    expect(open.getAttribute('aria-expanded')).toBe('false');
    fireEvent.click(open);
    expect(open.getAttribute('aria-expanded')).toBe('true');
    expect(screen.getByRole('button', { name: 'Close menu' })).toBeTruthy();
    fireEvent.keyDown(window, { key: 'Escape' });
    expect(open.getAttribute('aria-expanded')).toBe('false');
    expect(within(screen.getByRole('navigation', { name: 'Primary' })).getAllByRole('link').map((link) => link.textContent)).toEqual(['Today', 'Design', 'Monitor', 'Govern', 'Setup']);
    cleanup();
    render(<MemoryRouter initialEntries={['/evidence']}><Shell /></MemoryRouter>);
    expect(screen.getByRole('link', { name: 'Evidence' }).getAttribute('aria-current')).toBe('page');
    expect(screen.queryByRole('link', { name: 'Agents' })).toBeNull();
  });
});
