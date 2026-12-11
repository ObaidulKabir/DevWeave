import { act, cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { RepositorySettingsPanel } from '../src/components/RepositorySettingsPanel';
import { describeGitHub, whereToName, workMark } from '../src/lib/pullRequests';
import type { ConnectedRepository, PullRequest, WorkItem } from '../src/lib/types';
import { WorkPage } from '../src/pages/WorkPage';

const apiFetch = vi.hoisted(() => vi.fn());
vi.mock('../src/lib/api', async (original) => ({ ...(await original<typeof import('../src/lib/api')>()), apiFetch }));
vi.mock('../src/auth/AuthContext', () => ({ useAuth: () => ({ principalId: 'me' }) }));
const workspace = vi.hoisted(() => ({ current: {} as Record<string, unknown> }));
vi.mock('../src/workspace/WorkspaceContext', () => ({ useWorkspace: () => workspace.current }));

const pull = (over: Partial<PullRequest> = {}): PullRequest => ({
  repository: 'acme/shop', number: 7, title: 'Order a cake', url: 'https://github.com/acme/shop/pull/7', branch: 'w-1-order', state: 'Open', tests: 'Passed', failed: [], updatedAt: '2026-12-07T10:00:00Z', ...over,
});
const test = (name: string) => ({ name, url: `https://github.com/acme/shop/${name}` });

afterEach(() => {
  cleanup();
  vi.useRealTimers();
  apiFetch.mockReset();
});

describe('what GitHub knows, in words', () => {
  it('says what is wrong before anything else', () => {
    expect(describeGitHub([])).toBeNull();
    expect(describeGitHub([pull()])).toMatchObject({ short: 'not merged yet', explain: 'Its tests passed on GitHub. It is not merged yet.' });
    expect(describeGitHub([pull({ tests: 'Failed', failed: ['a', 'b', 'c', 'd'].map(test) })])).toMatchObject({ tone: 'attention', short: 'tests failed', explain: 'Tests failed on GitHub: a, b, c and 1 more.' });
    expect(describeGitHub([pull({ state: 'Merged' })])).toMatchObject({ tone: 'good', short: 'merged' });
    expect(describeGitHub([pull({ state: 'Merged', tests: 'Failed', failed: [test('a')] })])).toMatchObject({ tone: 'attention', explain: 'It was merged on GitHub although these tests failed: a.' });
    expect(describeGitHub([pull({ state: 'Closed' })])?.tone).toBe('attention');
    expect(describeGitHub([pull({ state: 'Draft', tests: 'None' })])?.explain).toContain('draft');
    // Two are open, and the second one is broken.
    expect(describeGitHub([pull(), pull({ number: 8, tests: 'Failed', failed: [test('a')] })])?.short).toBe('tests failed');
  });

  it('puts a key that is an ordinary word in brackets', () => {
    expect([workMark('W-12'), workMark('login'), workMark('ক')]).toEqual(['W-12', '[login]', '[ক]']);
  });

  it('names work only where DevWeave looks, and git allows no brackets in a branch name', () => {
    expect(whereToName('W-1', false)).toBe('its branch name');
    expect(whereToName('W-1', true)).toBe('its branch name or its title');
    expect(whereToName('login', true)).toBe('its title');
    expect(whereToName('login', false)).toBeNull();
  });
});

describe('GitHub on the Work page', () => {
  const item: WorkItem = { id: 'w1', key: 'W-1', title: 'Place an order', plannedState: 'Planned', reportedState: 'Completed', reportedBy: 'bot', verificationState: 'Unverified', approvalState: 'Pending', version: 3, dependsOn: [] };
  let repositories: ConnectedRepository[];
  let served: WorkItem[];

  function open(workItems: WorkItem[]) {
    served = workItems;
    const setWorkItems = vi.fn((next: WorkItem[]) => {
      workspace.current = { ...workspace.current, workItems: next };
    });
    workspace.current = {
      tenantId: 't1', project: { id: 'p1', name: 'Cakes' }, live: true, busy: false, workItems, setWorkItems, refresh: async () => undefined, run: async () => undefined,
      milestones: [], members: [], channels: [], knowledge: [], outline: { nodes: [], proposals: [], links: [] },
    };
    const page = () => <MemoryRouter initialEntries={['/work']}><WorkPage /></MemoryRouter>;
    const view = render(page());
    return { setWorkItems, again: () => view.rerender(page()) };
  }

  beforeEach(() => {
    repositories = [{ id: 'r1', repository: 'acme/shop', path: '/x', connectedAt: '2026-12-07T10:00:00Z' }];
    apiFetch.mockImplementation((path: string) => Promise.resolve(path.endsWith('/repositories') ? repositories : path.endsWith('/work-items') ? served : []));
  });

  it('says that tests failed where a person decides, and leads to the pull request on Source control', async () => {
    open([{ ...item, pullRequests: [pull({ tests: 'Failed', failed: [test('build')] })] }]);
    const page = screen.getByRole('article');
    expect(within(page).getByText('Tests failed on GitHub: build.').tagName).toBe('STRONG');
    expect(within(page).getByRole('link', { name: 'PR #7, tests failed' }).getAttribute('href')).toBe('/source-control#item-w1');
    expect(within(screen.getByRole('navigation', { name: 'Work' })).getByText('· tests failed')).toBeTruthy();
    // It is said, and the person still decides.
    expect(within(page).getByRole('button', { name: 'It is right' })).toBeTruthy();
    await screen.findByText(/against what GitHub says about its tests/);
  });

  it('says what to write when no pull request names the work, and offers to connect when nobody listens', async () => {
    open([item]);
    // Titles are not read unless somebody allowed it, so only the branch name counts.
    expect((await screen.findByText(/No pull request yet/)).textContent).toBe('No pull request yet. It shows up here when its branch name contains W-1.');
    cleanup();

    repositories = [{ ...repositories[0], pullRequestTitles: true }];
    open([item]);
    expect((await screen.findByText(/No pull request yet/)).textContent).toContain('when its branch name or its title contains W-1');
    cleanup();

    repositories = [{ ...repositories[0], pullRequestTitles: false }];
    open([{ ...item, key: 'login' }]);
    expect(await screen.findByText(/No pull request can show up here/)).toBeTruthy();
    expect(screen.getByRole('link', { name: 'Change that on Source control' }).getAttribute('href')).toBe('/source-control#github');
    cleanup();

    repositories = [];
    open([item]);
    expect((await screen.findByRole('link', { name: 'Connect GitHub' })).getAttribute('href')).toBe('/source-control#github');
    cleanup();

    open([{ ...item, reportedState: 'NotStarted', reportedBy: null }]);
    await act(async () => undefined);
    expect(screen.queryByText('On GitHub')).toBeNull();
  });

  it('keeps up while the page is open, but not over a newer answer', async () => {
    vi.useFakeTimers();
    const { setWorkItems, again } = open([item]);
    await act(() => vi.advanceTimersByTimeAsync(0));
    setWorkItems.mockClear();
    served = [{ ...item, pullRequests: [pull()] }];
    await act(() => vi.advanceTimersByTimeAsync(20_000));
    expect(setWorkItems).toHaveBeenCalledWith(served);
    again();
    expect(screen.getByText('Its tests passed on GitHub. It is not merged yet.')).toBeTruthy();

    // The question is on its way while the reader approves the work and the page is read again.
    setWorkItems.mockClear();
    let answer: (list: WorkItem[]) => void = () => undefined;
    apiFetch.mockImplementation(() => new Promise((resolve) => { answer = resolve; }));
    await act(() => vi.advanceTimersByTimeAsync(20_000));
    workspace.current = { ...workspace.current, workItems: [{ ...item, approvalState: 'Approved' }] };
    again();
    await act(async () => answer([item]));
    expect(setWorkItems).not.toHaveBeenCalled();
  });
});

describe('connecting a repository', () => {
  let repositories: ConnectedRepository[];
  const heard = (lastHeardAt: string | null): ConnectedRepository => ({ id: 'r1', repository: 'acme/shop', path: '/tenants/t1/projects/p1/repositories/r1/github', connectedAt: '2026-12-07T10:00:00Z', lastHeardAt });

  beforeEach(() => {
    repositories = [];
    workspace.current = { tenantId: 't1', project: { id: 'p1', name: 'Cakes' }, live: true, busy: false, run: (action: () => Promise<unknown>) => action().catch(() => undefined) };
    apiFetch.mockImplementation((_path: string, init?: RequestInit) => {
      if (init?.method === 'POST') {
        repositories = [heard(null)];
        return Promise.resolve({ repository: repositories[0], secret: 's3cret' });
      }
      if (init?.method === 'DELETE') repositories = [];
      if (init?.method === 'PUT') {
        repositories = repositories.map((entry) => ({ ...entry, ...JSON.parse(String(init.body)) }));
        return Promise.resolve(repositories[0]);
      }
      return Promise.resolve(repositories);
    });
  });

  it('gives everything to paste once, and says when GitHub has written', async () => {
    vi.useFakeTimers({ shouldAdvanceTime: true });
    render(<MemoryRouter><RepositorySettingsPanel /></MemoryRouter>);
    fireEvent.change(screen.getByLabelText(/Which repository/), { target: { value: ' acme/shop ' } });
    fireEvent.click(screen.getByRole('button', { name: 'Connect' }));

    expect(((await screen.findByLabelText(/^Payload URL/)) as HTMLInputElement).value).toBe(`${window.location.origin}/tenants/t1/projects/p1/repositories/r1/github`);
    expect((screen.getByLabelText(/^Secret/) as HTMLInputElement).value).toBe('s3cret');
    expect(screen.getByRole('link', { name: /a new webhook/ }).getAttribute('href')).toBe('https://github.com/acme/shop/settings/hooks/new');
    expect(apiFetch).toHaveBeenCalledWith('/tenants/t1/projects/p1/repositories', { method: 'POST', body: JSON.stringify({ repository: 'acme/shop' }) });
    expect(screen.getByRole('status').textContent).toBe('GitHub has not written yet.');

    repositories = [heard(new Date().toISOString())];
    await act(() => vi.advanceTimersByTimeAsync(5_000));
    expect(screen.getByRole('status').textContent).toMatch(/^It works\. GitHub last wrote today at /);
    expect(screen.queryByLabelText(/^Secret/)).toBeNull();
  });

  it('reads pull request titles only when somebody allows it', async () => {
    repositories = [heard('2026-12-07T10:00:00Z')];
    render(<MemoryRouter><RepositorySettingsPanel /></MemoryRouter>);
    const titles = (await screen.findByRole('checkbox', { name: /Read pull request titles/ })) as HTMLInputElement;
    expect(titles.checked).toBe(false);

    fireEvent.click(titles);
    await waitFor(() => expect((screen.getByRole('checkbox', { name: /Read pull request titles/ }) as HTMLInputElement).checked).toBe(true));
    expect(apiFetch).toHaveBeenCalledWith('/tenants/t1/projects/p1/repositories/r1/allowed-data', { method: 'PUT', body: JSON.stringify({ pullRequestTitles: true, changedPaths: false }) });

    fireEvent.click(screen.getByRole('checkbox', { name: /Read pull request titles/ }));
    await waitFor(() => expect((screen.getByRole('checkbox', { name: /Read pull request titles/ }) as HTMLInputElement).checked).toBe(false));
    expect(apiFetch).toHaveBeenLastCalledWith('/tenants/t1/projects/p1/repositories');
    expect(apiFetch).toHaveBeenCalledWith('/tenants/t1/projects/p1/repositories/r1/allowed-data', { method: 'PUT', body: JSON.stringify({ pullRequestTitles: false, changedPaths: false }) });

    // The names of changed files are a choice of their own, and making it leaves the other one alone.
    fireEvent.click(screen.getByRole('checkbox', { name: /Read the names of changed files/ }));
    await waitFor(() => expect((screen.getByRole('checkbox', { name: /Read the names of changed files/ }) as HTMLInputElement).checked).toBe(true));
    expect((screen.getByRole('checkbox', { name: /Read pull request titles/ }) as HTMLInputElement).checked).toBe(false);
  });

  it('asks before it stops something that works', async () => {
    repositories = [heard('2026-12-07T10:00:00Z')];
    render(<MemoryRouter><RepositorySettingsPanel /></MemoryRouter>);
    fireEvent.click(await screen.findByRole('button', { name: 'Set it up again' }));
    expect(screen.getByText(/stops working at once/)).toBeTruthy();
    fireEvent.click(screen.getByRole('button', { name: 'Keep it as it is' }));
    fireEvent.click(screen.getByRole('button', { name: 'Disconnect' }));
    expect(apiFetch.mock.calls.every(([, init]) => init === undefined)).toBe(true);
    fireEvent.click(screen.getByRole('button', { name: 'Yes, disconnect' }));
    await waitFor(() => expect(screen.queryByText('acme/shop')).toBeNull());
    expect(apiFetch).toHaveBeenCalledWith('/tenants/t1/projects/p1/repositories/r1', { method: 'DELETE' });
  });
});
