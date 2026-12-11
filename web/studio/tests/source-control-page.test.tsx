import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { ApiError } from '../src/lib/api';
import { gitHubCommit, gitHubRepository, groupPointers, nextStage, webAddress, withoutDoubles, workRows } from '../src/lib/sourceControl';
import type { ChangeSet, CodebaseTarget, IntegrationQueueItem, MergeReadiness, PullRequest, SourceControlFinding, SourceControlRules, WorkItem, WorkPackageStatus } from '../src/lib/types';
import { tabOf, workFlow } from '../src/lib/workFlow';
import { SourceControlPage } from '../src/pages/SourceControlPage';

const apiFetch = vi.hoisted(() => vi.fn());
vi.mock('../src/lib/api', async (original) => ({ ...(await original<typeof import('../src/lib/api')>()), apiFetch }));
vi.mock('../src/auth/AuthContext', () => ({ useAuth: () => ({ principalId: 'me' }) }));
const workspace = vi.hoisted(() => ({ current: {} as Record<string, unknown> }));
vi.mock('../src/workspace/WorkspaceContext', () => ({ useWorkspace: () => workspace.current }));

const OLD = '1'.repeat(40);
const NEW = '2'.repeat(40);
const PROJECT = '/tenants/t1/projects/p1';

const pointer = (over: Partial<CodebaseTarget> = {}): CodebaseTarget => ({
  id: 'c1', provider: 'github', repositoryId: 'acme/shop', targetBranch: 'main', baseCommitSha: OLD, canonicalRef: '', createdAt: '2026-12-01T10:00:00Z', state: 'Accepted', isPrimary: true, ...over,
});
const changeSet = (over: Partial<ChangeSet> = {}): ChangeSet => ({
  id: 's1', workPackageId: 'w1', packageKey: 'checkout', packageObjective: 'Build checkout', workItemIds: [], provider: 'github', repositoryId: 'acme/shop', targetBranch: 'main', commitSha: NEW,
  commitUrl: `https://github.com/acme/shop/commit/${NEW}`, providerRef: 'github:pr/42', pullRequestUrl: 'https://github.com/acme/shop/pull/42', changedPaths: ['src/Cart.cs'], recordedAt: '2026-12-09T10:00:00Z', ...over,
});
const pull = (over: Partial<PullRequest> = {}): PullRequest => ({
  repository: 'acme/shop', number: 7, title: '', url: 'https://github.com/acme/shop/pull/7', branch: 'w-1-order', state: 'Open', tests: 'Passed', failed: [], updatedAt: '2026-12-10T10:00:00Z', ...over,
});
const workPackage = (over: Partial<WorkPackageStatus> = {}) => ({
  id: 'w1', campaignId: 'k1', key: 'checkout', objective: 'Build checkout', status: 'Available', workItemIds: [], latestWorkthrough: null, ...over,
}) as unknown as WorkPackageStatus;
const rules = (over: Partial<SourceControlRules> = {}): SourceControlRules => ({
  version: 0, history: [], controls: [
    { control: 'AgentPointers', name: 'Agents add repositories', says: 'An agent can add a repository.', mode: 'Off', modes: ['Off', 'Watch', 'Enforce'], needs: null },
    { control: 'MergeCheck', name: 'Merge only with DevWeave’s check', says: 'GitHub merges only then.', mode: 'Off', modes: ['Off'], needs: 'Needs the DevWeave GitHub App.' },
  ], ...over,
});
const merge = (workPackageId: string, asks: [string, boolean, string][], over: Partial<MergeReadiness> = {}): MergeReadiness => ({
  repository: 'acme/shop', number: 7, url: 'https://github.com/acme/shop/pull/7', branch: 'devweave/x', headSha: NEW, workPackageId, objective: workPackageId, draft: false,
  ready: asks.every(([, met]) => met), asks: asks.map(([ask, met, says]) => ({ ask, met, says })), ...over,
});
const workItem = (over: Partial<WorkItem> = {}) => ({ id: 'i1', key: 'W-1', title: 'Place an order', pullRequests: [], ...over }) as unknown as WorkItem;

afterEach(() => {
  cleanup();
  apiFetch.mockReset();
});

describe('what the page works out by itself', () => {
  it('makes links only of what can be trusted', () => {
    expect(gitHubCommit('github', 'acme/shop', OLD)).toBe(`https://github.com/acme/shop/commit/${OLD}`);
    expect(gitHubRepository('gitlab', 'acme/shop')).toBeNull();
    for (const odd of ['acme', 'acme/shop/../../evil', '../evil', 'acme/..', 'acme/shop?x=1', 'evil.example#/shop']) expect(gitHubRepository('github', odd)).toBeNull();
    expect(gitHubCommit('github', 'acme/shop', 'main')).toBeNull();
    expect([webAddress('https://ci.example/1'), webAddress('javascript:alert(1)'), webAddress('http://ci.example'), webAddress(null)]).toEqual(['https://ci.example/1', null, null, null]);
  });

  it('puts one repository together, the primary entry first', () => {
    const groups = groupPointers([
      pointer({ id: 'old', createdAt: '2026-11-01T00:00:00Z' }),
      pointer({ id: 'new', repositoryId: 'Acme/Shop', isPrimary: false, createdAt: '2026-12-05T00:00:00Z' }),
      pointer({ id: 'gone', state: 'Retired', isPrimary: false }),
      pointer({ id: 'admin', repositoryId: 'acme/admin' }),
    ]);
    expect(groups.map((group) => [group.key, group.pointers.map((entry) => entry.id), group.retired.map((entry) => entry.id)])).toEqual([
      ['github:acme/admin', ['admin'], []],
      ['github:acme/shop', ['old', 'new'], ['gone']],
    ]);
  });

  it('shows each pull request and commit once, and loses none', () => {
    const items = [workItem({ pullRequests: [pull()] }), workItem({ id: 'i2', key: 'W-2', pullRequests: [pull()] }), workItem({ id: 'i3', key: 'W-3', pullRequests: [pull({ url: 'x', number: 9, updatedAt: '2026-12-11T10:00:00Z' })] }), workItem({ id: 'i4', key: 'W-4' })];
    const rows = workRows([workPackage({ workItemIds: ['i1', 'i2'] }), workPackage({ id: 'quiet', key: 'quiet' })], [changeSet(), changeSet({ id: 's2', workPackageId: 'lost', packageKey: null, packageObjective: null })], items);
    expect(rows.map((row) => [row.key, row.changeSets.length, row.pullRequests.map((entry) => entry.number)])).toEqual([
      ['W-3', 0, [9]],
      ['checkout', 1, [7]],
      ['lost', 1, []],
    ]);
  });

  it('shows a commit once when an agent reported it and GitHub confirmed it', () => {
    const report = changeSet({ id: 'agent', commitSha: NEW.slice(0, 7), origin: 'Agent', onGitHub: 'Confirmed' });
    const pushed = changeSet({ id: 'pushed', origin: 'GitHub' });
    const other = changeSet({ id: 'other', origin: 'GitHub', commitSha: OLD });
    expect(withoutDoubles([report, pushed, other]).map((entry) => entry.id)).toEqual(['agent', 'other']);
    expect(withoutDoubles([changeSet({ id: 'agent', origin: 'Agent', onGitHub: 'NotSeen' }), pushed]).map((entry) => entry.id)).toEqual(['agent', 'pushed']);
  });

  it('knows which step usually comes next', () => {
    expect(['Queued', 'Processing', 'Reviewed', 'Tested', 'Merged', 'Verified'].map(nextStage)).toEqual(['Reviewed', 'Reviewed', 'Tested', 'Accept', 'Accept', 'Accept']);
  });
});

describe('the Source control page', () => {
  let answers: Record<string, unknown>;
  const posts = () => apiFetch.mock.calls.filter(([, init]) => init?.method === 'POST').map(([path, init]) => [path, init.body ? JSON.parse(String(init.body)) : undefined]);

  function open(at = '/source-control') {
    return render(<MemoryRouter initialEntries={[at]}><SourceControlPage /></MemoryRouter>);
  }
  const card = async (name: string) => (await screen.findAllByRole('listitem', { name }))[0]!;
  const section = async (name: string) => (await screen.findByRole('heading', { level: 2, name })).closest('section')!;

  /** Clicks a button as soon as it can be clicked. While something is being saved, none of them can. */
  async function press(button: () => HTMLElement) {
    await waitFor(() => expect((button() as HTMLButtonElement).disabled).toBe(false));
    fireEvent.click(button());
  }

  beforeEach(() => {
    workspace.current = {
      tenantId: 't1', project: { id: 'p1', name: 'Cakes' }, live: true, connection: 'online', busy: false, members: [], workItems: [], setWorkItems: vi.fn(),
    };
    answers = {
      [`${PROJECT}/coordination/codebase-targets?includeRetired=true`]: [pointer()],
      [`${PROJECT}/coordination/campaigns`]: [{ id: 'k1', objective: 'Open the shop', executionMode: 'Mediated', status: 'Active', baselineId: 'b', createdAt: '2026-12-02T10:00:00Z', pins: [{ codebaseTargetId: 'c1', provider: 'github', repositoryId: 'acme/shop', targetBranch: 'main', baseCommitSha: OLD }] }],
      [`${PROJECT}/coordination/campaigns/k1/packages`]: [workPackage()],
      [`${PROJECT}/coordination/change-sets`]: [changeSet()],
      [`${PROJECT}/coordination/integration-queue`]: [{ id: 'q1', status: 'Queued', createdAt: '2026-12-09T11:00:00Z', changeSet: changeSet() }],
      [`${PROJECT}/references`]: [{ id: 'r1', type: 'Repository', externalId: 'acme/shop docs', url: 'javascript:alert(1)' }, { id: 'r2', type: 'Database', externalId: 'orders-db' }],
      '/tenants/t1/integrations?projectId=p1': [{ id: 'n1', provider: 'github', scope: 'project:01c081ad-c101-464d-b59c-91e26cf1d793/repo:acme/shop', credentialReference: null, status: 'Connected', allowedMetadataFields: ['pull_request.number'] }],
      [`${PROJECT}/repositories`]: [{ id: 'g1', repository: 'acme/shop', path: '/x', connectedAt: '2026-12-07T10:00:00Z', lastHeardAt: '2026-12-10T10:00:00Z' }],
      [`${PROJECT}/work-items`]: [],
      [`${PROJECT}/source-control/policy`]: rules(),
      [`${PROJECT}/source-control/findings`]: [],
      [`${PROJECT}/source-control/merge-readiness`]: [],
    };
    apiFetch.mockImplementation((path: string, init?: RequestInit) => {
      if (init?.method === 'POST') return Promise.resolve({ id: 'done' });
      return path in answers ? Promise.resolve(answers[path]) : Promise.reject(new Error(`404 ${path}`));
    });
  });

  it('has three tabs, and shows the work first', async () => {
    open();
    const work = within(await card('Build checkout'));
    expect(work.getByText('An agent asks you to look at it and accept it.')).toBeTruthy();
    expect(within(work.getByRole('list', { name: 'How far it is' })).getAllByRole('listitem').map((step) => step.textContent)).toEqual(['✓Pushed: done', 'Agent says it works: not yet', 'Accepted: not yet', 'Merged: not yet']);
    expect(work.getAllByRole('link', { name: 'pull request #42' })[0]!.getAttribute('href')).toBe('https://github.com/acme/shop/pull/42');
    expect(work.getByText('src/Cart.cs')).toBeTruthy();
    const tabs = within(screen.getByRole('navigation', { name: 'Source control' })).getAllByRole('link');
    expect(tabs.map((link) => [link.getAttribute('href'), link.getAttribute('aria-current')])).toEqual([['/source-control#work', 'page'], ['/source-control#repositories', null], ['/source-control#controls', null]]);
    expect(tabs[0]!.textContent).toBe('Work1 waiting for a person');
    expect(screen.queryByRole('heading', { name: 'Repositories' })).toBeNull();

    fireEvent.click(tabs[1]!);
    const repositories = within(await section('Repositories'));
    expect(repositories.getByRole('link', { name: 'acme/shop' }).getAttribute('href')).toBe('https://github.com/acme/shop');
    expect(repositories.getByText('Primary')).toBeTruthy();
    expect(repositories.getByText(/used by 1 campaign$/)).toBeTruthy();
    expect(repositories.queryByRole('button', { name: 'Make primary' })).toBeNull();
    expect(await within(await section('GitHub')).findByText(/^It works\./)).toBeTruthy();
    expect(within(await section('Where campaigns started')).getByRole('link', { name: OLD.slice(0, 7) }).getAttribute('href')).toBe(`https://github.com/acme/shop/commit/${OLD}`);
    // A reference is a link only when it is a web address, and one to a database is not about source control.
    const record = within(await section('On record elsewhere'));
    expect(record.getByText('acme/shop docs').closest('a')).toBeNull();
    expect(record.queryByText('orders-db')).toBeNull();
    expect(record.getByText('github, acme/shop')).toBeTruthy();
    expect(record.getByText(/so it is not shown/)).toBeTruthy();
    expect(screen.queryByRole('listitem', { name: 'Build checkout' })).toBeNull();

    // Addresses from before lead to the tab that has that part now.
    expect(['#integration', '#noticed', '#package-w1', '#item-i1', '#github', '#pins', '#setup', '#controls', '#gone', ''].map(tabOf)).toEqual(['work', 'work', 'work', 'work', 'repositories', 'repositories', 'repositories', 'controls', null, null]);
  });

  it('retires, restores, makes primary and adds a repository', async () => {
    answers[`${PROJECT}/coordination/codebase-targets?includeRetired=true`] = [pointer(), pointer({ id: 'c2', baseCommitSha: NEW, isPrimary: false }), pointer({ id: 'c3', state: 'Retired', isPrimary: false, retiredAt: '2026-12-08T10:00:00Z' })];
    open('/source-control#repositories');
    const repositories = within(await section('Repositories'));
    await press(() => repositories.getByRole('button', { name: 'Make primary' }));
    await waitFor(() => expect(posts()).toHaveLength(1));
    await press(() => repositories.getAllByRole('button', { name: 'Retire' })[0]);
    await waitFor(() => expect(posts()).toHaveLength(2));
    await press(() => repositories.getByRole('button', { name: 'Bring back' }));
    await waitFor(() => expect(posts()).toHaveLength(3));

    await press(() => repositories.getByRole('button', { name: 'Add one by hand' }));
    expect((repositories.getByRole('button', { name: 'Add' }) as HTMLButtonElement).disabled).toBe(true);
    fireEvent.change(repositories.getByLabelText('GitHub repository'), { target: { value: ' acme/admin ' } });
    fireEvent.change(repositories.getByLabelText('Commit'), { target: { value: NEW } });
    await press(() => repositories.getByRole('button', { name: 'Add' }));
    await waitFor(() => expect(repositories.queryByLabelText('Commit')).toBeNull());
    expect(posts()).toEqual([
      [`${PROJECT}/coordination/codebase-targets/c2/primary`, undefined],
      [`${PROJECT}/coordination/codebase-targets/c1/retire`, undefined],
      [`${PROJECT}/coordination/codebase-targets/c3/restore`, undefined],
      [`${PROJECT}/coordination/codebase-targets`, { provider: 'github', repositoryId: 'acme/admin', targetBranch: 'main', baseCommitSha: NEW }],
    ]);
  });

  it('shows what an agent added, and lets a person accept or decline it', async () => {
    answers[`${PROJECT}/coordination/codebase-targets?includeRetired=true`] = [pointer({ needsLook: true, addedByAgent: 'a1' }), pointer({ id: 'c2', baseCommitSha: NEW, isPrimary: false, state: 'Proposed', addedByAgent: 'a1' })];
    open('/source-control#repositories');
    const repositories = within(await section('Repositories'));
    const waiting = within(repositories.getByRole('list', { name: 'Waiting for you' }));
    expect(waiting.getByText(/No campaign can start from it until/)).toBeTruthy();
    expect(within(screen.getByRole('navigation', { name: 'Source control' })).getByRole('link', { name: /^Repositories/ }).textContent).toContain('1 waiting for a person');
    await press(() => waiting.getByRole('button', { name: 'Accept' }));
    await waitFor(() => expect(posts()).toHaveLength(1));
    await press(() => repositories.getByRole('button', { name: 'Decline' }));
    await waitFor(() => expect(posts()).toHaveLength(2));
    await press(() => repositories.getByRole('button', { name: 'It is right' }));
    await waitFor(() => expect(posts().map(([path]) => path)).toEqual(['c2/accept', 'c2/retire', 'c1/accept'].map((rest) => `${PROJECT}/coordination/codebase-targets/${rest}`)));
  });

  it('changes a rule only with a reason, and shows who changed it before', async () => {
    const after = rules({ version: 1, history: [{ version: 1, modes: { AgentPointers: 'Enforce' }, changedBy: 'me', changedAt: '2026-12-11T10:00:00Z', reason: 'We choose.' }] });
    after.controls[0].mode = 'Enforce';
    const usual = apiFetch.getMockImplementation()!;
    const puts: unknown[] = [];
    apiFetch.mockImplementation((path: string, init?: RequestInit) => {
      if (init?.method !== 'PUT') return usual(path, init);
      puts.push([path, JSON.parse(String(init.body))]);
      return puts.length === 1 ? Promise.reject(new ApiError(409, '', path, JSON.stringify({ error: 'Somebody else changed the rules in the meantime.' }))) : Promise.resolve(after);
    });
    open('/source-control#controls');
    const controls = within(await section('Agent controls'));
    const mode = await controls.findByLabelText('Agents add repositories') as HTMLSelectElement;
    expect(controls.queryByRole('button', { name: 'Save' })).toBeNull();
    expect(controls.getByText('1 not available yet')).toBeTruthy();
    expect(controls.getByText(/Needs the DevWeave GitHub App/)).toBeTruthy();

    fireEvent.change(mode, { target: { value: 'Enforce' } });
    expect((controls.getByRole('button', { name: 'Save' }) as HTMLButtonElement).disabled).toBe(true);
    fireEvent.change(controls.getByLabelText('Why do you change this?'), { target: { value: ' We choose. ' } });
    await press(() => controls.getByRole('button', { name: 'Save' }));
    expect((await controls.findByRole('alert')).textContent).toBe('Somebody else changed the rules in the meantime.');
    await press(() => controls.getByRole('button', { name: 'Save' }));
    expect(await controls.findByText('Version 1')).toBeTruthy();
    expect(controls.getByText('Agents add repositories: Enforce')).toBeTruthy();
    expect(controls.queryByRole('button', { name: 'Save' })).toBeNull();
    expect(puts[1]).toEqual([`${PROJECT}/source-control/policy`, { expectedVersion: 0, modes: { AgentPointers: 'Enforce' }, reason: 'We choose.' }]);
  });

  it('says what was noticed about pushes, and when GitHub does not tell about them', async () => {
    const finding: SourceControlFinding = {
      id: 'f1', control: 'LeaseScope', controlName: 'Stay inside the scope of the lease', mode: 'Watch', outcome: 'Flagged', says: 'Changed 1 file outside the scope of the lease (src/Shop): src/Pay/Card.cs.',
      repository: 'acme/shop', branch: 'devweave/W-1-1f3a9c2e', commitSha: NEW, commitUrl: `https://github.com/acme/shop/commit/${NEW}`, workPackageId: 'w1', packageKey: 'checkout', agentId: 'a1', seenAt: '2026-12-11T10:00:00Z',
    };
    answers[`${PROJECT}/source-control/findings`] = [finding];
    answers[`${PROJECT}/coordination/change-sets`] = [changeSet({ origin: 'Agent', onGitHub: 'NotSeen' }), changeSet({ id: 's2', origin: 'GitHub', commitSha: OLD, providerRef: 'github:branch/devweave/W-1-1f3a9c2e', pullRequestUrl: null })];
    answers[`${PROJECT}/source-control/policy`] = rules({ controls: [{ control: 'LeaseScope', name: 'Stay inside the scope of the lease', says: 'Watch notes it.', mode: 'Watch', modes: ['Off', 'Watch'], needs: null }] });
    open();
    const work = within(await card('Build checkout'));
    const noticed = within(work.getByRole('list', { name: 'What DevWeave noticed' }));
    expect(noticed.getByText('Breaks a rule')).toBeTruthy();
    expect(noticed.getByText(/outside the scope of the lease \(src\/Shop\)/)).toBeTruthy();
    expect(noticed.getByRole('link', { name: NEW.slice(0, 7) }).getAttribute('href')).toBe(finding.commitUrl);
    expect(work.getByText('Pushed').textContent).toBe('Pushed: needs a look');
    expect(work.getByText('Not seen on the lease’s branch')).toBeTruthy();
    expect(work.getByText('From GitHub')).toBeTruthy();
    cleanup();
    // The webhook was set up when DevWeave still asked to leave pushes out.
    open('/source-control#controls');
    expect(await within(await section('Agent controls')).findByText(/GitHub has not told about any push yet/)).toBeTruthy();
    cleanup();

    answers[`${PROJECT}/source-control/findings`] = [];
    answers[`${PROJECT}/source-control/policy`] = rules();
    open();
    expect(await screen.findByText(/does not compare pushes with your rules yet/)).toBeTruthy();
    expect(screen.queryByText(/GitHub has not told about any push yet/)).toBeNull();
  });

  it('accepts or rejects with one button, and asks first', async () => {
    open();
    const asked = () => within(screen.getByRole('region', { name: 'Asked to integrate' }));
    await screen.findByRole('region', { name: 'Asked to integrate' });
    expect(asked().getByText('An agent asks to integrate this')).toBeTruthy();
    await press(() => asked().getByRole('button', { name: 'Accept…' }));
    const sure = within(screen.getByRole('dialog', { name: 'Accept this integration?' }));
    expect(posts()).toHaveLength(0);
    fireEvent.click(sure.getByRole('button', { name: 'Cancel' }));
    expect(posts()).toHaveLength(0);
    await press(() => asked().getByRole('button', { name: 'Accept…' }));
    fireEvent.click(within(screen.getByRole('dialog')).getByRole('button', { name: 'Accept' }));
    await waitFor(() => expect(posts()).toEqual([[`${PROJECT}/coordination/integration-queue/q1/decide`, { expectedFence: 0 }]]));

    await press(() => asked().getByRole('button', { name: 'Reject…' }));
    const why = within(screen.getByRole('dialog', { name: 'Reject this integration?' }));
    expect((why.getByRole('button', { name: 'Reject' }) as HTMLButtonElement).disabled).toBe(true);
    fireEvent.change(why.getByLabelText('Why'), { target: { value: ' The total is wrong. ' } });
    fireEvent.click(why.getByRole('button', { name: 'Reject' }));
    await waitFor(() => expect(posts()[1]).toEqual([`${PROJECT}/coordination/integration-queue/q1/reject`, { reason: 'The total is wrong.' }]));

    // Steps before the decision can be written down, and need not be.
    expect((asked().getByLabelText('Step') as HTMLSelectElement).value).toBe('Reviewed');
    fireEvent.change(asked().getByLabelText('Note'), { target: { value: 'Read it.' } });
    await press(() => asked().getByRole('button', { name: 'Record' }));
    await waitFor(() => expect(posts()[2]).toEqual([`${PROJECT}/coordination/integration-queue/q1/stage`, { stage: 'Reviewed', note: 'Read it.' }]));
  });

  it('says why something was refused beside what was clicked, and keeps what was typed', async () => {
    const usual = apiFetch.getMockImplementation()!;
    apiFetch.mockImplementation((path: string, init?: RequestInit) => (init?.method === 'POST' ? Promise.reject(path.endsWith('/retire') ? new ApiError(404, '', path) : new ApiError(400, '', path, JSON.stringify({ error: 'The content policy does not allow this note.' })))
      : usual(path, init)));
    open();
    const integration = within(await screen.findByRole('region', { name: 'Asked to integrate' }));
    fireEvent.change(integration.getByLabelText('Note'), { target: { value: 'Read it.' } });
    fireEvent.click(integration.getByRole('button', { name: 'Record' }));
    expect((await integration.findByRole('alert')).textContent).toBe('The content policy does not allow this note.');
    expect((integration.getByLabelText('Note') as HTMLInputElement).value).toBe('Read it.');

    fireEvent.click(screen.getByRole('link', { name: 'Repositories' }));
    const repositories = within(await section('Repositories'));
    fireEvent.click(repositories.getByRole('button', { name: 'Retire' }));
    expect((await repositories.findByRole('alert')).textContent).toBe('This was not found, or you may not do this here.');

    const gitHub = within(await section('GitHub'));
    fireEvent.change(await gitHub.findByLabelText(/Connect another repository/), { target: { value: 'acme' } });
    await press(() => gitHub.getByRole('button', { name: 'Connect' }));
    expect((await gitHub.findByRole('alert')).textContent).toBe('The content policy does not allow this note.');
  });

  it('puts what waits for a person first, then what goes on, and folds what is merged', async () => {
    const packages = ['ready', 'early', 'busy', 'done'].map((id) => workPackage({ id, key: id, objective: `Build ${id}` }));
    const sets = packages.map((entry, index) => changeSet({ id: `s-${entry.id}`, workPackageId: entry.id, recordedAt: `2026-12-0${index + 1}T10:00:00Z`, changedPaths: [] }));
    const asked = (id: string, status: string, state: string): IntegrationQueueItem => ({ id: `q-${id}`, status, createdAt: '2026-12-09T11:00:00Z', changeSet: sets.find((set) => set.workPackageId === id), onGitHub: { number: 7, url: 'https://github.com/acme/shop/pull/7', state, changedAt: '2026-12-09T12:00:00Z' } });
    answers[`${PROJECT}/coordination/campaigns/k1/packages`] = packages;
    answers[`${PROJECT}/coordination/change-sets`] = sets;
    answers[`${PROJECT}/coordination/integration-queue`] = [asked('ready', 'Accepted', 'Open'), asked('early', 'Queued', 'Merged'), asked('done', 'Accepted', 'Merged')];
    answers[`${PROJECT}/source-control/merge-readiness`] = [merge('ready', [['Accepted', true, 'Accepted.']]), merge('busy', [['Accepted', false, 'No person accepted it.'], ['OnPlan', true, 'On the plan.']])];
    open('/source-control#package-done');
    const names = async (group: string) => within(await screen.findByRole('list', { name: group })).getAllByRole('listitem').flatMap((item) => item.getAttribute('aria-label') ?? []);
    expect(await names('Needs you')).toEqual(['Build early', 'Build ready']);
    expect(await names('Under way')).toEqual(['Build busy']);
    // A link to merged work opens the list it is in.
    expect(screen.getByText('Merged (1)').closest('details')!.open).toBe(true);
    expect(within(await card('Build ready')).getByText('Everything is there. Merge pull request #7 on GitHub.')).toBeTruthy();
    expect(within(await card('Build early')).getByText('It was merged on GitHub before anybody accepted it here.')).toBeTruthy();
    const busy = within(await card('Build busy'));
    // What the steps show already is not said again.
    expect(busy.getByText(/is not ready to merge yet/)).toBeTruthy();
    expect([busy.queryByText('No person accepted it.'), busy.queryByText('On the plan.')]).toEqual([null, null]);
    expect(within(await card('Build done')).getByText(/^Merged on GitHub, /)).toBeTruthy();
  });

  it('keeps apart what was pushed, reported, accepted and merged', () => {
    const row = workRows([workPackage()], [changeSet()], [])[0]!;
    const ask = (status: string, over = {}): IntegrationQueueItem => ({ id: status, status, createdAt: '2026-12-09T11:00:00Z', changeSet: changeSet(), ...over });
    const steps = (flow: ReturnType<typeof workFlow>) => Object.values(flow.steps).join(' ') + ` | ${flow.group}`;
    expect(steps(workFlow(row, [], [], []))).toBe('done open open open | going');
    expect(steps(workFlow(row, [ask('Accepted')], [], []))).toBe('done open done open | going');
    expect(steps(workFlow(row, [ask('Rejected')], [], []))).toBe('done open problem open | going');
    // A newer commit has to be accepted again, also when an earlier one was.
    expect(workFlow(row, [ask('Accepted')], [merge('w1', [['Accepted', false, 'An earlier commit.']])], []).steps.accepted).toBe('open');
    expect(workFlow(row, [], [merge('w1', [['OnPlan', false, 'The work cannot go on.']])], []).says).toBe('The work cannot go on.');
    expect(steps(workFlow({ ...row, report: { kind: 'Blocked', outcome: 'x', blockedReason: 'No access.' } as never }, [], [], []))).toBe('done problem open open | you');
    expect(steps(workFlow({ ...row, pullRequests: [pull({ state: 'Merged' })] }, [], [], []))).toBe('done open open done | merged');
    // An agent reports once, on the package or on the work items it stands for. The newest report counts.
    const ofItems = { ...row, itemIds: ['a', 'b'] };
    const said = (id: string, reportedState: string) => workItem({ id, key: id, title: 'Cart', reportedState, updatedAt: '2026-12-09T12:00:00Z' });
    expect(workFlow(ofItems, [], [], [], [said('a', 'Completed'), said('b', 'Completed')]).steps.reported).toBe('done');
    expect(workFlow(ofItems, [], [], [], [said('a', 'Completed'), said('b', 'NotStarted')]).steps.reported).toBe('open');
    expect(workFlow(ofItems, [], [], [], [said('a', 'Completed'), said('b', 'Blocked')]).says).toBe('Its agent is stuck on b Cart.');
    const blocked = { kind: 'Blocked', outcome: 'x', blockedReason: 'No access.', recordedAt: '2026-12-09T11:00:00Z' } as never;
    expect(workFlow({ ...ofItems, report: blocked }, [], [], [], [said('a', 'Completed'), said('b', 'Completed')]).steps.reported).toBe('done');
    // It goes on after a merge: there is an open pull request again.
    expect(workFlow({ ...row, pullRequests: [pull({ state: 'Merged' }), pull({ number: 8 })] }, [], [], []).group).toBe('going');
    expect(workRows([workPackage({ id: 'quiet' })], [], [], new Set(['quiet'])).map((entry) => entry.id)).toEqual(['quiet']);
  });

  it('loses nothing that belongs to no work', async () => {
    answers[`${PROJECT}/coordination/integration-queue`] = [{ id: 'q2', status: 'Rejected', outcome: 'Rejected: The total is wrong.', createdAt: '2026-12-09T11:00:00Z', decidedAt: '2026-12-09T12:00:00Z', changeSet: null }];
    open();
    const rest = within(await section('Not part of any work above'));
    expect(rest.getByText('Rejected: The total is wrong.')).toBeTruthy();
    expect(rest.queryByRole('button', { name: 'Accept…' })).toBeNull();
    expect(screen.getByText('Nothing is waiting for you.')).toBeTruthy();
  });

  it('tells a list that could not be read from an empty one', async () => {
    for (const path of ['codebase-targets?includeRetired=true', 'campaigns', 'change-sets', 'integration-queue']) delete answers[`${PROJECT}/coordination/${path}`];
    open();
    expect((await screen.findByRole('alert')).textContent).toContain('Could not be read: the reported commits, the requests to integrate.');
    fireEvent.click(screen.getByRole('link', { name: 'Repositories' }));
    expect(screen.getAllByRole('alert').map((alert) => alert.textContent)).toEqual([
      'The repositories could not be read. Reload the page to try again.', 'The campaigns could not be read. Reload the page to try again.',
    ]);
  });

  it('leads a new project through the set up', async () => {
    for (const path of Object.keys(answers)) answers[path] = [];
    delete answers['/tenants/t1/integrations?projectId=p1'];
    open();
    const setup = within(await section('Set up'));
    expect(setup.getAllByText(', not done yet')).toHaveLength(4);
    expect(setup.getByRole('link', { name: 'Connect the repository' }).getAttribute('href')).toBe('/source-control#github');
    expect(screen.queryByRole('heading', { name: 'On record elsewhere' })).toBeNull();
    expect(screen.getByText(/No repository yet/)).toBeTruthy();
    cleanup();

    answers[`${PROJECT}/coordination/codebase-targets?includeRetired=true`] = [pointer()];
    answers[`${PROJECT}/repositories`] = [{ id: 'g1', repository: 'acme/shop', path: '/x', connectedAt: '2026-12-07T10:00:00Z', lastHeardAt: '2026-12-10T10:00:00Z' }];
    workspace.current = { ...workspace.current, workItems: [workItem({ pullRequests: [pull()] })] };
    open();
    expect(await screen.findByRole('listitem', { name: 'Place an order' })).toBeTruthy();
    fireEvent.click(screen.getByRole('link', { name: 'Repositories' }));
    expect(await screen.findByText('Set up is done.')).toBeTruthy();
  });

  it('shows a pull request with its failed tests, and by its number when DevWeave may not keep the title', async () => {
    workspace.current = { ...workspace.current, workItems: [workItem({ pullRequests: [pull({ tests: 'Failed', failed: [{ name: 'build', url: 'https://github.com/acme/shop/runs/1' }] })] })] };
    open();
    const work = within(await card('Place an order'));
    expect(work.getByRole('link', { name: '#7' }).getAttribute('href')).toBe('https://github.com/acme/shop/pull/7');
    expect(work.getByRole('link', { name: 'build' }).getAttribute('href')).toBe('https://github.com/acme/shop/runs/1');
  });

  it('goes to the part a link names once it is there', async () => {
    const scrolled: string[] = [];
    Element.prototype.scrollIntoView = function scrollIntoView(this: Element) { scrolled.push(this.id); };
    try {
      open('/source-control#integration');
      await screen.findByRole('heading', { name: /^Needs you/ });
      await waitFor(() => expect(scrolled).toContain('integration'));
      cleanup();

      // One piece of work, also when its package stands for it, and the part itself when it is not listed.
      workspace.current = { ...workspace.current, workItems: [workItem()] };
      answers[`${PROJECT}/coordination/campaigns/k1/packages`] = [workPackage({ workItemIds: ['i1'] })];
      for (const [hash, place] of [['item-i1', 'item-i1'], ['package-w1', 'package-w1'], ['item-gone', 'work']]) {
        scrolled.length = 0;
        open(`/source-control#${hash}`);
        await waitFor(() => expect(scrolled).toContain(place));
        cleanup();
      }
    } finally {
      Reflect.deleteProperty(Element.prototype, 'scrollIntoView');
    }
  });
});
