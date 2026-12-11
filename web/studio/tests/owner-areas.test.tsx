import { act, cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { Link, MemoryRouter, Route, Routes } from 'react-router-dom';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { Shell } from '../src/components/Shell';
import { areaOf, AREAS, pageAddress } from '../src/lib/areas';
import { lastVisit, planProgress, summarize } from '../src/lib/progress';
import type { HistoryEntry, Milestone, WorkItem } from '../src/lib/types';
import { WaitingProvider, waitingGroups, type WaitingFacts } from '../src/lib/waiting';
import { AreaPage } from '../src/pages/AreaPage';
import { TenantAppsPage } from '../src/pages/TenantAppsPage';
import { TodayPage } from '../src/pages/TodayPage';

const apiFetch = vi.hoisted(() => vi.fn());
const workspace = vi.hoisted(() => ({ current: {} as Record<string, unknown> }));
vi.mock('../src/lib/api', async (original) => ({ ...(await original<typeof import('../src/lib/api')>()), apiFetch }));
vi.mock('../src/auth/AuthContext', () => ({ useAuth: () => ({ principalId: 'me', logout: vi.fn(), source: 'session' }) }));
vi.mock('../src/workspace/WorkspaceContext', () => ({ useWorkspace: () => workspace.current }));

const P = '/tenants/t1/projects/p1';
const ago = (minutes: number) => new Date(Date.now() - minutes * 60_000).toISOString();
const item = (key: string, over: Partial<WorkItem> = {}) => ({
  id: key, key, title: `Build ${key}`, plannedState: 'Ready', reportedState: 'NotStarted', verificationState: 'Unverified', approvalState: 'Pending', dependsOn: [], updatedAt: ago(5), ...over,
}) as unknown as WorkItem;
const done = { reportedState: 'Completed', verificationState: 'Verified', approvalState: 'Approved' };
const step = (id: string, action: string, minutes: number, over: Partial<HistoryEntry> = {}): HistoryEntry => ({ id, at: ago(minutes), actorId: 'b1', actor: 'builder@example.test', byAgent: true, action, subject: 'W-1 Build W-1', ...over });
const NONE: WaitingFacts = { packages: [], changeSets: [], queue: [], merges: [], findings: [], stopped: [], repositories: [], planProposals: 0, expansions: [], workProposals: [], relationProposals: 0, grants: 0 };

let answers: Record<string, unknown>;
const run = async (work: () => Promise<unknown>) => work();
const refresh = async () => undefined;
beforeEach(() => {
  window.localStorage.clear();
  window.scrollTo = vi.fn() as never;
  answers = {};
  apiFetch.mockReset();
  apiFetch.mockImplementation(async (path: string, init?: RequestInit) => (init?.method === 'POST' ? { id: 'done' } : answers[path] ?? []));
  workspace.current = {
    tenantId: 't1', project: { id: 'p1', name: 'Cake shop', key: 'cakes', mayManage: true }, projects: [{ id: 'p1', name: 'Cake shop', key: 'cakes' }], live: true, connection: 'online', busy: false, error: null,
    knowledge: [{ id: 'k', key: 'K-1', title: 'Sell cakes', state: 'Approved' }], relationships: [], workItems: [], milestones: [], evidence: [], members: [], campaigns: [], channels: [], metrics: [], runtimes: [],
    outline: { nodes: [], links: [], proposals: [] }, managesWorkspace: true, workspaceRole: 'Owner', run, refresh, refreshProjects: refresh, setProjectId: vi.fn(), setWorkItems: vi.fn(), setKnowledge: vi.fn(), setEvidence: vi.fn(),
  };
});
afterEach(() => {
  cleanup();
  vi.useRealTimers();
});

describe('the areas', () => {
  it('have a place for every page, and know the two areas that share Source control', () => {
    const before = ['/apps', '/agents', '/plan-map', '/plan-outline', '/plan-import', '/plan-versions', '/knowledge', '/documents', '/specifications', '/catalog', '/work', '/activity', '/evidence', '/live', '/coordination', '/source-control', '/reports', '/commercial', '/settings'];
    expect(before.filter((path) => areaOf(path, '') === null)).toEqual([]);
    expect(['#controls', '#github', '#pins', '#package-1', '#work', ''].map((hash) => areaOf('/source-control', hash)?.id)).toEqual(['govern', 'setup', 'setup', 'monitor', 'monitor', 'monitor']);
    expect([areaOf('/today', '')?.id, areaOf('/design/', '')?.id, areaOf('/gone', '')]).toEqual(['today', 'design', null]);
    const addresses = AREAS.flatMap((area) => [area.to, ...area.pages.map((page) => page.to)]);
    expect(new Set(addresses).size).toBe(addresses.length);
    expect(pageAddress('/source-control', '#setup')).toBe('/source-control#repositories');
    expect([areaOf('/work', '#board')?.id, areaOf('/work', '')?.id]).toEqual(['design', 'monitor']);
  });
});

describe('what waits', () => {
  const known = { knowledge: [], workItems: [] as WorkItem[], evidence: [] };
  const keys = (facts: Partial<WaitingFacts>, more = {}) => waitingGroups({ ...NONE, ...facts }, { ...known, ...more }).map((group) => `${group.key} ${group.count}`);

  it('says nothing when nothing waits, and names each thing once', () => {
    expect(keys({})).toEqual([]);
    const workItems = [
      item('W-1', { reportedState: 'Blocked' }), item('W-2', { reportedState: 'Completed' }), item('W-3', { reportedState: 'Completed', verificationState: 'Verified', approvalState: 'Rejected' }), item('W-4', done),
      item('W-5', { reportedState: 'InProgress', claim: { state: 'NeedsAttention', reclaimCount: 0 } }),
    ];
    expect(keys({}, { workItems })).toEqual(['stuck 1', 'to-check 2', 'abandoned 1']);
    // Work that Source control already lists as stuck is not listed a second time.
    const packages = [{ id: 'w', key: 'w', objective: 'Build the cart', status: 'Available', workItemIds: ['W-1'], latestWorkthrough: { kind: 'Blocked', outcome: 'x', blockedReason: 'No access.', recordedAt: ago(1) } }] as never;
    expect(keys({ packages, stopped: [{ id: 'w', objective: 'Build the cart' }] }, { workItems: [workItems[0]] })).toEqual(['merging 1']);
  });

  it('leads to the pull request that only has to be merged on GitHub', () => {
    const packages = [{ id: 'w', key: 'w', objective: 'Build the cart', status: 'Available', workItemIds: [] }] as never;
    const changeSets = [{ id: 's', workPackageId: 'w', commitSha: '2'.repeat(40), providerRef: 'github:pr/7', changedPaths: [], recordedAt: ago(9) }] as never;
    const merges = [{ repository: 'acme/cakes', number: 7, url: 'https://github.com/acme/cakes/pull/7', branch: 'b', headSha: '2'.repeat(40), workPackageId: 'w', objective: 'Build the cart', draft: false, ready: true, asks: [] }];
    const [group] = waitingGroups({ ...NONE, packages, changeSets, merges }, known);
    expect([group.key, group.things[0].away]).toEqual(['merging', { url: 'https://github.com/acme/cakes/pull/7', text: 'Open pull request #7 on GitHub' }]);
  });

  it('puts each decision in the area where it is made', () => {
    const groups = waitingGroups({ ...NONE, planProposals: 2, grants: 1, repositories: [{ id: 'r', repositoryId: 'acme/shop' }] as never }, { ...known, knowledge: [{ id: 'k', key: 'K-1', title: 'Cart', state: 'Proposed', typeId: 'spec.decision' }] as never });
    expect(groups.map((group) => [group.area, group.label])).toEqual([['design', '2 plans agents proposed'], ['design', '1 specification to decide'], ['govern', '1 permission an agent asks for'], ['setup', '1 repository an agent added']]);
  });
});

describe('is it going as planned', () => {
  it('counts each piece of work once, and says what is late', () => {
    const now = new Date();
    const milestone = (id: string, dueMinutesAgo: number, state = 'Planned') => ({ id, key: id, title: id, state, dueAt: ago(dueMinutesAgo) }) as Milestone;
    const items = [
      item('W-1', { ...done, milestoneId: 'first' }), item('W-2', { reportedState: 'Completed', milestoneId: 'first' }), item('W-3', { reportedState: 'InProgress', claim: { state: 'Overdue', reclaimCount: 0 }, milestoneId: 'next' }),
      item('W-4'), item('W-5', { dependsOn: ['W-4'] }), item('W-6', { plannedState: 'Cancelled' }),
    ];
    const progress = planProgress(items, [milestone('next', -600), milestone('first', 60), milestone('over', 60, 'Completed')], now);
    expect([progress.total, progress.done, progress.person, progress.building, progress.toCome, progress.overdue]).toEqual([5, 1, 1, 1, 2, 1]);
    expect(progress.done + progress.person + progress.building + progress.toCome).toBe(progress.total);
    expect(progress.milestones.map((entry) => [entry.id, entry.late, entry.done, entry.total])).toEqual([['first', true, 1, 2], ['next', false, 0, 1]]);
  });

  it('remembers the visit before this one', () => {
    const start = Date.now();
    const at = (minutes: number) => lastVisit('p1', start + minutes * 60_000);
    expect([at(0), at(5), at(20)]).toEqual([null, null, null]);
    // Looked at until minute 20, and again two hours later. Coming back soon after that is still the same visit.
    expect([at(140), at(150)]).toEqual([start + 20 * 60_000, start + 20 * 60_000]);
    expect(lastVisit('p2', start)).toBeNull();
  });

  it('adds steps up in words, without counting progress as a start', () => {
    const steps = [step('1', 'work.reported.completed', 5), step('2', 'work.reported.inprogress', 6), step('3', 'work.reported.inprogress', 9), step('4', 'change_set.recorded', 7), step('5', 'plan.baseline.locked', 8)];
    expect(summarize(steps, new Set(['2']))).toEqual(['1 piece of work finished', '1 commit', 'the plan was locked', '1 started']);
  });
});

describe('Today', () => {
  const open = () => render(<MemoryRouter initialEntries={['/today']}><WaitingProvider><TodayPage /></WaitingProvider></MemoryRouter>);

  it('answers what needs me, how it goes, who works and what happened', async () => {
    const workItems = [item('W-1', done), item('W-2', { reportedState: 'Completed' })];
    workspace.current = { ...workspace.current, workItems, projects: [{ id: 'p1', name: 'Cake shop', key: 'cakes' }, { id: 'p2', name: 'Bakery', key: 'bakery' }] };
    const changeSet = { id: 's', workPackageId: 'w', packageKey: 'w', packageObjective: 'Build the cart', workItemIds: [], commitSha: '2'.repeat(40), providerRef: 'github:pr/1', changedPaths: [], recordedAt: ago(4) };
    Object.assign(answers, {
      [`${P}/work-items`]: workItems,
      [`${P}/coordination/campaigns`]: [{ id: 'c', status: 'Active' }],
      [`${P}/coordination/campaigns/c/packages`]: [{ id: 'w', key: 'w', objective: 'Build the cart', status: 'Available', canProgress: true, workItemIds: [] }],
      [`${P}/coordination/change-sets`]: [changeSet],
      [`${P}/coordination/integration-queue`]: [{ id: 'q', status: 'Queued', createdAt: ago(3), changeSet }],
      [`${P}/coordination/runtimes`]: [{ id: 'r', principalId: 'b1', runtimeClass: 'x', status: 'Connected', lastHeartbeatAt: ago(1) }],
      [`${P}/coordination/leases`]: [{ id: 'l', workPackageId: 'w', runtimeId: 'r', resourceScope: 'src', fence: 1, state: 'Active', createdAt: ago(30), expiresAt: ago(-60) }],
      [`${P}/history?limit=200`]: [step('1', 'work.reported.completed', 30), step('2', 'change_set.recorded', 60 * 30)],
      '/tenants/t1/agents': [{ id: 'b1', alias: 'Builder', email: 'b@x' }],
      '/tenants/t1/plan-coverage': [{ projectId: 'p1', planVersion: 2, version: '1.1', waiting: 0, outside: [] }, { projectId: 'p2', planVersion: 0, waiting: 1, outside: [] }],
    });
    open();
    expect(await screen.findByRole('heading', { name: 'Needs you (2)' })).toBeTruthy();
    expect(within(screen.getByRole('listitem', { name: '1 finished piece of work to check' })).getByRole('link', { name: 'W-2 Build W-2' }).getAttribute('href')).toBe('/work?item=W-2');

    const progress = within(screen.getByRole('region', { name: 'Is it going as planned?' }));
    expect(progress.getByText('1 of 2').parentElement!.textContent).toBe('1 of 2 pieces of work is done.');
    expect(await progress.findByText('Plan v1.1')).toBeTruthy();
    expect(progress.getByText(/Nothing is late, and all work still to start is in the locked plan/)).toBeTruthy();
    expect(apiFetch.mock.calls.filter(([path]) => path === `${P}/work-items`).length).toBeGreaterThan(0);
    expect(workspace.current.setWorkItems).not.toHaveBeenCalled();
    await waitFor(() => expect(screen.getByRole('region', { name: 'Who is doing what' }).textContent).toContain('Builder working: Build the cart'));
    // Nobody was here before, so it is about the last day.
    const since = screen.getByRole('region', { name: 'In the last day' });
    expect(since.textContent).toContain('1 piece of work finished.');
    expect(since.textContent).not.toContain('commit');
    const others = within(screen.getByRole('region', { name: 'Your other applications' }));
    expect(others.getByText('No locked plan')).toBeTruthy();
    fireEvent.click(others.getByRole('button', { name: 'Look at this one' }));
    expect(workspace.current.setProjectId).toHaveBeenCalledWith('p2');

    // The decision is made right here, and then the list is read again.
    const asked = () => apiFetch.mock.calls.filter(([path]) => path === `${P}/coordination/integration-queue`).length;
    const before = asked();
    fireEvent.click(screen.getByRole('button', { name: 'Accept…' }));
    fireEvent.click(within(screen.getByRole('dialog')).getByRole('button', { name: 'Accept' }));
    await waitFor(() => expect(asked()).toBeGreaterThan(before));
    expect(apiFetch.mock.calls.find(([, init]) => init?.method === 'POST')![0]).toBe(`${P}/coordination/integration-queue/q/decide`);
  });

  it('shows a member what waits, without the decision', async () => {
    workspace.current = { ...workspace.current, project: { id: 'p1', name: 'Cake shop', key: 'cakes', mayManage: false }, managesWorkspace: false };
    answers[`${P}/coordination/integration-queue`] = [{ id: 'q', status: 'Queued', createdAt: ago(3), changeSet: null }];
    open();
    expect(await screen.findByRole('heading', { name: 'Waits for an Owner or Admin (1)' })).toBeTruthy();
    expect(screen.queryByRole('button', { name: 'Accept…' })).toBeNull();
    // The words fit somebody who does not decide too.
    expect(screen.getByRole('link', { name: 'Look at it' }).getAttribute('href')).toBe('/source-control#work');
    expect(screen.getByText('A person accepts it, or puts right what is in the way.')).toBeTruthy();
    expect(apiFetch.mock.calls.some(([path]) => String(path).endsWith('/grants'))).toBe(false);
  });

  it('lists the standards nobody decided yet, the costly ones first, and nothing when all are decided', async () => {
    const topic = (id: string, title: string, dependedOnBy: number, suggested?: string) => ({ topic: { id, title, domain: 'data' }, default: suggested ?? null, dependedOnBy });
    answers[`${P}/spec/open-topics`] = [topic('db.engine', 'Database engine', 3, 'postgresql'), topic('db.access', 'Data access', 1), topic('a', 'A', 0), topic('b', 'B', 0), topic('c', 'C', 0)];
    const { unmount } = open();
    const card = within(await screen.findByRole('region', { name: 'Standards still to decide (5)' }));
    expect(card.getAllByRole('listitem').map((row) => row.textContent)).toEqual([
      'Database enginedata3 other standards depend on it.The catalog recommends “postgresql”.',
      'Data accessdataOne other standard depends on it.',
      'Adata',
      'Bdata',
    ]);
    expect(card.getByText('and 1 more')).toBeTruthy();
    unmount();
    answers[`${P}/spec/open-topics`] = [];
    open();
    await screen.findByRole('heading', { name: /Needs you/ });
    expect(screen.queryByText(/Standards still to decide/)).toBeNull();
  });

  it('does not say that nothing waits when it could not read everything', async () => {
    const answer = apiFetch.getMockImplementation()!;
    apiFetch.mockImplementation(async (path: string, init?: RequestInit) => {
      if (path === `${P}/coordination/integration-queue`) throw new Error('down');
      return answer(path, init);
    });
    open();
    expect((await screen.findByText(/there may be more/)).getAttribute('role')).toBe('alert');
    expect(screen.queryByText('Nothing is waiting.')).toBeNull();
  });

  it('says why work is stuck', async () => {
    workspace.current = { ...workspace.current, workItems: [item('W-3', { reportedState: 'Blocked' })] };
    answers[`${P}/history?limit=200`] = [step('1', 'work.reported.blocked', 5, { subject: 'W-3 Build W-3', detail: 'I need a test card.' })];
    open();
    const stuck = await screen.findByRole('listitem', { name: '1 piece of work is stuck' });
    await waitFor(() => expect(stuck.textContent).toContain('I need a test card.'));
  });

  it('starts a new workspace with its first application', () => {
    workspace.current = { ...workspace.current, project: undefined, projects: [], live: false, connection: 'online', knowledge: [] };
    open();
    expect(screen.getByRole('link', { name: 'Create the first one' }).getAttribute('href')).toBe('/apps#new-application');
  });
});

describe('the menu', () => {
  const app = (at: string) => render(
    <MemoryRouter initialEntries={[at]}>
      <Routes>
        <Route element={<WaitingProvider><Shell /></WaitingProvider>}>
          <Route path="design" element={<AreaPage area="design" />} />
          <Route path="govern" element={<AreaPage area="govern" />} />
          <Route path="apps" element={<TenantAppsPage />} />
          <Route path="*" element={<Link to="/design">Go on</Link>} />
        </Route>
      </Routes>
    </MemoryRouter>,
  );
  const menu = () => within(screen.getByRole('navigation', { name: 'Primary' }));

  it('shows five areas, the pages of the one somebody is in, and how much waits where', async () => {
    workspace.current = {
      ...workspace.current, workItems: [item('W-1'), item('W-2', { dependsOn: ['W-1'] }), item('W-3')], milestones: [{ id: 'm', key: 'M', title: 'M', state: 'Planned' }],
      knowledge: [{ id: 'a', key: 'K-1', title: 'A', state: 'Approved' }, { id: 'b', key: 'K-2', title: 'B', state: 'Approved' }], relationships: [{ id: 'r', status: 'Active' }, { id: 'old', status: 'Revoked' }],
    };
    answers[`${P}/plan-import-proposals/`] = [{ status: 'Proposed' }, { status: 'Approved' }];
    answers['/tenants/t1/agents'] = [{ id: 'a' }];
    answers['/tenants/t1/agents/a/grants'] = [{ status: 'Proposed' }];
    app('/source-control#controls');
    await waitFor(() => expect(menu().getByRole('link', { name: 'Today 2 waiting for you' })).toBeTruthy());
    expect(menu().getAllByRole('link').map((link) => link.textContent!.replace(/\d.*/, ''))).toEqual(['Today', 'Design', 'Monitor', 'Govern', 'Agents', 'Rules for agents', 'Evidence', 'Reports', 'Setup']);
    expect(menu().getByRole('link', { name: 'Rules for agents' }).getAttribute('aria-current')).toBe('page');

    fireEvent.click(menu().getByRole('link', { name: 'Design 1 waiting for you' }));
    expect(screen.getByText('What are we building, and is the plan ready?')).toBeTruthy();
    // Only what is decided in this area.
    expect(screen.getByRole('heading', { name: 'Needs you (1)' })).toBeTruthy();
    expect(within(screen.getByRole('navigation', { name: 'Pages of Design' })).getAllByRole('link')).toHaveLength(5);
    const pictures = within(screen.getByRole('region', { name: 'See the plan' })).getAllByRole('link');
    expect(pictures.map((link) => link.getAttribute('href'))).toEqual(['/knowledge', '/work#board', '/plan-map']);
    expect(pictures.map((link) => /(\d.*?for other work|\d+ items?, \d+ connections?)/.exec(link.textContent!)?.[0])).toEqual(['2 items, 1 connection', '3 pieces of work in 1 milestone, 1 waits for other work', undefined]);
  });

  it('reads once for the whole app, and again on the next page', async () => {
    vi.useFakeTimers({ shouldAdvanceTime: true });
    app('/anything');
    const reads = () => apiFetch.mock.calls.filter(([path]) => path === `${P}/coordination/integration-queue`).length;
    await waitFor(() => expect(reads()).toBe(1));
    await act(async () => { await vi.advanceTimersByTimeAsync(6_000); });
    expect(reads()).toBe(1);
    fireEvent.click(screen.getByRole('link', { name: 'Go on' }));
    await waitFor(() => expect(reads()).toBe(2));
  });
});
