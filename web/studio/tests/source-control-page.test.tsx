import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { ApiError } from '../src/lib/api';
import { gitHubCommit, gitHubRepository, groupPointers, nextStage, webAddress, withoutDoubles, workRows } from '../src/lib/sourceControl';
import type { ChangeSet, CodebaseTarget, IntegrationQueueItem, PullRequest, SourceControlFinding, SourceControlRules, WorkItem, WorkPackageStatus } from '../src/lib/types';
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
    expect(['Queued', 'Processing', 'Reviewed', 'Tested', 'Merged', 'Verified'].map(nextStage)).toEqual(['Reviewed', 'Reviewed', 'Tested', 'Merged', 'Verified', 'Accept']);
  });
});

describe('the Source control page', () => {
  let answers: Record<string, unknown>;
  const posts = () => apiFetch.mock.calls.filter(([, init]) => init?.method === 'POST').map(([path, init]) => [path, init.body ? JSON.parse(String(init.body)) : undefined]);

  function open(at = '/source-control') {
    return render(<MemoryRouter initialEntries={[at]}><SourceControlPage /></MemoryRouter>);
  }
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
    };
    apiFetch.mockImplementation((path: string, init?: RequestInit) => {
      if (init?.method === 'POST') return Promise.resolve({ id: 'done' });
      return path in answers ? Promise.resolve(answers[path]) : Promise.reject(new Error(`404 ${path}`));
    });
  });

  it('brings everything together in seven parts', async () => {
    open();
    const repositories = within(await section('Repositories'));
    expect(repositories.getByRole('link', { name: 'acme/shop' }).getAttribute('href')).toBe('https://github.com/acme/shop');
    expect(repositories.getByText('Primary')).toBeTruthy();
    expect(repositories.getByText(/used by 1 campaign$/)).toBeTruthy();
    expect(repositories.queryByRole('button', { name: 'Make primary' })).toBeNull();

    expect(await within(await section('GitHub')).findByText(/^It works\./)).toBeTruthy();
    expect(within(await section('Pinned commits')).getByRole('link', { name: OLD.slice(0, 7) }).getAttribute('href')).toBe(`https://github.com/acme/shop/commit/${OLD}`);

    const work = within(await section('Work in GitHub'));
    expect(work.getByText('Build checkout')).toBeTruthy();
    expect(work.getByRole('link', { name: 'pull request #42' }).getAttribute('href')).toBe('https://github.com/acme/shop/pull/42');
    expect(work.getByText('src/Cart.cs')).toBeTruthy();

    // A reference is a link only when it is a web address, and one to a database is not about source control.
    const record = within(await section('On record elsewhere'));
    expect(record.getByText('acme/shop docs').closest('a')).toBeNull();
    expect(record.queryByText('orders-db')).toBeNull();
    expect(record.getByText('github, acme/shop')).toBeTruthy();
    expect(record.getByText(/so it is not shown/)).toBeTruthy();

    const parts = within(screen.getByRole('navigation', { name: 'On this page' })).getAllByRole('link');
    expect(parts.map((link) => link.getAttribute('href'))).toEqual(['repositories', 'pins', 'work', 'noticed', 'integration', 'controls', 'setup'].map((id) => `/source-control#${id}`));
    parts.forEach((link) => expect(document.getElementById(link.getAttribute('href')!.split('#')[1])).toBeTruthy());
  });

  it('retires, restores, makes primary and adds a repository', async () => {
    answers[`${PROJECT}/coordination/codebase-targets?includeRetired=true`] = [pointer(), pointer({ id: 'c2', baseCommitSha: NEW, isPrimary: false }), pointer({ id: 'c3', state: 'Retired', isPrimary: false, retiredAt: '2026-12-08T10:00:00Z' })];
    open();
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
    open();
    const repositories = within(await section('Repositories'));
    const waiting = within(repositories.getByRole('list', { name: 'Waiting for you' }));
    expect(waiting.getByText(/No campaign can start from it until/)).toBeTruthy();
    expect(within(screen.getByRole('navigation', { name: 'On this page' })).getByRole('link', { name: /^Repositories/ }).textContent).toContain('1 waiting for a person');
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
    open();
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
    const noticed = within(await section('What DevWeave noticed'));
    expect(noticed.getByText('Breaks a rule')).toBeTruthy();
    expect(noticed.getByText(/outside the scope of the lease \(src\/Shop\)/)).toBeTruthy();
    expect(noticed.getByRole('link', { name: NEW.slice(0, 7) }).getAttribute('href')).toBe(finding.commitUrl);
    expect(noticed.getByRole('link', { name: 'checkout' }).getAttribute('href')).toBe('/source-control#package-w1');
    const work = within(await section('Work in GitHub'));
    expect(work.getByText('Not seen on the lease’s branch')).toBeTruthy();
    expect(work.getByText('From GitHub')).toBeTruthy();
    // The webhook was set up when DevWeave still asked to leave pushes out.
    expect(await within(await section('Agent controls')).findByText(/GitHub has not told about any push yet/)).toBeTruthy();
    cleanup();

    answers[`${PROJECT}/source-control/findings`] = [];
    answers[`${PROJECT}/source-control/policy`] = rules();
    open();
    expect(await within(await section('What DevWeave noticed')).findByText(/No rule about pushes is on/)).toBeTruthy();
    expect(screen.queryByText(/GitHub has not told about any push yet/)).toBeNull();
  });

  it('records a step with a note, and asks before a decision that cannot be undone', async () => {
    open();
    const integration = within(await section('Integration'));
    const record = () => integration.getByRole('button', { name: /^(Record|Accept…|Reject…)$/ }) as HTMLButtonElement;
    expect((integration.getByLabelText('Next step') as HTMLSelectElement).value).toBe('Reviewed');
    expect(record().disabled).toBe(true);
    fireEvent.change(integration.getByLabelText('Note'), { target: { value: 'Read it.' } });
    await press(record);
    await waitFor(() => expect(posts()).toEqual([[`${PROJECT}/coordination/integration-queue/q1/stage`, { stage: 'Reviewed', note: 'Read it.' }]]));

    fireEvent.change(integration.getByLabelText('Next step'), { target: { value: 'Accept' } });
    await press(record);
    const asked = within(screen.getByRole('dialog', { name: 'Accept this integration?' }));
    expect(posts()).toHaveLength(1);
    fireEvent.click(asked.getByRole('button', { name: 'Cancel' }));
    expect(posts()).toHaveLength(1);

    fireEvent.change(integration.getByLabelText('Next step'), { target: { value: 'Reject' } });
    fireEvent.change(integration.getByLabelText('Why'), { target: { value: 'The total is wrong.' } });
    await press(record);
    fireEvent.click(within(screen.getByRole('dialog', { name: 'Reject this integration?' })).getByRole('button', { name: 'Reject' }));
    await waitFor(() => expect(posts()[1]).toEqual([`${PROJECT}/coordination/integration-queue/q1/reject`, { reason: 'The total is wrong.' }]));
  });

  it('says why something was refused beside what was clicked, and keeps what was typed', async () => {
    const usual = apiFetch.getMockImplementation()!;
    apiFetch.mockImplementation((path: string, init?: RequestInit) => (init?.method === 'POST' ? Promise.reject(path.endsWith('/retire') ? new ApiError(404, '', path) : new ApiError(400, '', path, JSON.stringify({ error: 'The content policy does not allow this note.' })))
      : usual(path, init)));
    open();
    const integration = within(await section('Integration'));
    fireEvent.change(integration.getByLabelText('Note'), { target: { value: 'Read it.' } });
    fireEvent.click(integration.getByRole('button', { name: 'Record' }));
    expect((await integration.findByRole('alert')).textContent).toBe('The content policy does not allow this note.');
    expect((integration.getByLabelText('Note') as HTMLInputElement).value).toBe('Read it.');

    const repositories = within(await section('Repositories'));
    fireEvent.click(repositories.getByRole('button', { name: 'Retire' }));
    expect((await repositories.findByRole('alert')).textContent).toBe('This was not found, or you may not do this here.');

    const gitHub = within(await section('GitHub'));
    fireEvent.change(await gitHub.findByLabelText(/Connect another repository/), { target: { value: 'acme' } });
    await press(() => gitHub.getByRole('button', { name: 'Connect' }));
    expect((await gitHub.findByRole('alert')).textContent).toBe('The content policy does not allow this note.');
  });

  it('folds what is decided, and offers nothing to do with it', async () => {
    const decided: IntegrationQueueItem = { id: 'q2', status: 'Rejected', outcome: 'Rejected: The total is wrong.', createdAt: '2026-12-09T11:00:00Z', decidedAt: '2026-12-09T12:00:00Z', changeSet: null };
    answers[`${PROJECT}/coordination/integration-queue`] = [decided];
    open();
    const integration = within(await section('Integration'));
    expect(integration.getByText('Nothing is waiting for you.')).toBeTruthy();
    expect(integration.getByText('1 decided')).toBeTruthy();
    expect(integration.queryByLabelText('Next step')).toBeNull();
  });

  it('tells a list that could not be read from an empty one', async () => {
    for (const path of ['codebase-targets?includeRetired=true', 'campaigns', 'change-sets', 'integration-queue']) delete answers[`${PROJECT}/coordination/${path}`];
    open();
    await section('Repositories');
    expect(screen.getAllByRole('alert').map((alert) => alert.textContent)).toEqual([
      'The repositories could not be read. Reload the page to try again.', 'The campaigns could not be read. Reload the page to try again.',
      'The reported commits could not be read. Reload the page to try again.', 'The requests could not be read. Reload the page to try again.',
    ]);
    expect(screen.queryByText(/No agent has asked/)).toBeNull();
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
    const done = within(await section('Set up'));
    await waitFor(() => expect(done.getAllByText(', done')).toHaveLength(4));
  });

  it('shows a pull request with its failed tests, and by its number when DevWeave may not keep the title', async () => {
    workspace.current = { ...workspace.current, workItems: [workItem({ pullRequests: [pull({ tests: 'Failed', failed: [{ name: 'build', url: 'https://github.com/acme/shop/runs/1' }] })] })] };
    open();
    const work = within(await section('Work in GitHub'));
    expect(work.getByRole('link', { name: '#7' }).getAttribute('href')).toBe('https://github.com/acme/shop/pull/7');
    expect(work.getByRole('link', { name: 'build' }).getAttribute('href')).toBe('https://github.com/acme/shop/runs/1');
  });

  it('goes to the part a link names once it is there', async () => {
    const scrolled: string[] = [];
    Element.prototype.scrollIntoView = function scrollIntoView(this: Element) { scrolled.push(this.id); };
    try {
      open('/source-control#integration');
      await section('Integration');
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
