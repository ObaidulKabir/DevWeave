import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { MemoryRouter, Route, Routes, useLocation } from 'react-router-dom';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { pullRequestInShort } from '../src/lib/pullRequests';
import type { PullRequest } from '../src/lib/types';
import { CoordinationPage } from '../src/pages/CoordinationPage';
import { LiveOperationsPage } from '../src/pages/LiveOperationsPage';
import { PlanImportPage } from '../src/pages/PlanImportPage';
import { SettingsPage } from '../src/pages/SettingsPage';
import { TenantAppsPage } from '../src/pages/TenantAppsPage';

/** ADR-003: source control is seen and done on one page. The others only say a little about it and lead there. */

const apiFetch = vi.hoisted(() => vi.fn());
vi.mock('../src/lib/api', async (original) => ({ ...(await original<typeof import('../src/lib/api')>()), apiFetch }));
vi.mock('../src/auth/AuthContext', () => ({ useAuth: () => ({ principalId: 'me', logout: vi.fn(), source: 'session' }) }));
const workspace = vi.hoisted(() => ({ current: {} as Record<string, unknown> }));
vi.mock('../src/workspace/WorkspaceContext', () => ({ useWorkspace: () => workspace.current }));

const PROJECT = '/tenants/t1/projects/p1';
const target = (id: string, repositoryId: string, over = {}) => ({
  id, provider: 'github', repositoryId, targetBranch: 'main', baseCommitSha: id.repeat(40).slice(0, 40), canonicalRef: '', createdAt: '2026-12-01T10:00:00Z', state: 'Accepted', isPrimary: false, ...over,
});

let answers: Record<string, unknown>;
const bodies = (end: string) => apiFetch.mock.calls.filter(([path, init]) => init?.method === 'POST' && path.endsWith(end)).map(([, init]) => JSON.parse(String(init.body)));

beforeEach(() => {
  answers = {};
  workspace.current = {
    tenantId: 't1', project: { id: 'p1', name: 'Cakes', key: 'cakes' }, projects: [], live: true, connection: 'online', busy: false, error: null,
    metrics: [], knowledge: [], relationships: [], workItems: [], milestones: [], outline: { nodes: [], links: [], proposals: [] }, activities: [], evidence: [], members: [], campaigns: [], channels: [], runtimes: [], mcp: null,
    run: STEADY_RUN, refresh: STEADY_REFRESH, setCampaigns: vi.fn(), setWorkItems: vi.fn(),
  };
  apiFetch.mockImplementation((path: string, init?: RequestInit) => (init?.method === 'POST' ? Promise.resolve(answers[`POST ${path}`] ?? { id: 'made' })
    : path in answers ? Promise.resolve(answers[path]) : Promise.reject(new Error(`404 ${path}`))));
});
// The real workspace hands out the same functions each time. Pages load again when they change.
const STEADY_RUN = (action: () => Promise<unknown>) => action().catch(() => undefined);
const STEADY_REFRESH = async () => undefined;

afterEach(() => {
  cleanup();
  apiFetch.mockReset();
});

const open = (page: React.ReactElement, at = '/') => render(<MemoryRouter initialEntries={[at]}>{page}</MemoryRouter>);

describe('Applications', () => {
  it('counts repositories in one line that leads to Source control', async () => {
    answers[`${PROJECT}/coordination/codebase-targets`] = [target('a', 'acme/shop'), target('b', 'Acme/Shop'), target('c', 'acme/admin')];
    open(<TenantAppsPage />);
    const link = await screen.findByRole('link', { name: 'Source control' });
    await waitFor(() => expect(link.parentElement!.textContent).toBe('Source control: 2 repositories'));
    expect(link.getAttribute('href')).toBe('/source-control#repositories');
    expect(screen.queryByText('Linked repositories')).toBeNull();
  });
});

describe('Coordination', () => {
  beforeEach(() => {
    answers[`${PROJECT}/coordination/baselines`] = [{ id: 'b1', planVersion: 1, goal: 'Sell cakes' }];
    answers[`${PROJECT}/coordination/plan-status`] = { currentPlanVersion: 1, campaigns: [] };
  });

  it('starts from a repository on Source control, the primary one first, and takes none typed in', async () => {
    answers[`${PROJECT}/coordination/codebase-targets`] = [target('a', 'acme/shop'), target('b', 'acme/shop', { isPrimary: true })];
    open(<CoordinationPage />);
    const choice = (await screen.findByLabelText('Repository and commit to start from')) as HTMLSelectElement;
    expect(choice.value).toBe('b');
    expect([...choice.options].map((option) => option.textContent)).toEqual(['acme/shop @ main (aaaaaaa)', 'acme/shop @ main (bbbbbbb), primary']);
    expect(screen.getByRole('link', { name: 'Manage on Source control' }).getAttribute('href')).toBe('/source-control#repositories');
    expect(screen.queryByPlaceholderText(/owner\/repo/)).toBeNull();

    fireEvent.click(screen.getByRole('button', { name: 'Start campaign' }));
    fireEvent.click(within(screen.getByRole('dialog')).getByRole('button', { name: 'Start campaign' }));
    await waitFor(() => expect(bodies('/campaigns')).toHaveLength(1));
    expect(bodies('/campaigns')[0].codebaseTargetIds).toEqual(['b']);
    expect(bodies('/codebase-targets')).toEqual([]);
  });

  it('says where to add a repository when there is none', async () => {
    open(<CoordinationPage />);
    expect((await screen.findByRole('link', { name: 'add it on Source control' })).getAttribute('href')).toBe('/source-control#repositories');
    expect((screen.getByRole('button', { name: 'Start campaign' }) as HTMLButtonElement).disabled).toBe(true);
  });
});

describe('Plan review', () => {
  const payload = {
    idempotencyKey: 'plan', requireEmptyProject: false, outline: [], relations: [], milestones: [], workItems: [],
    knowledge: ['one', 'two'].map((ref) => ({ ref, key: ref, title: `Fact ${ref}`, typeId: 't', schemaVersion: '1', classification: 'Internal', representationKind: 'Json', content: '{}', reason: '' })),
    codebaseTargets: [{ ref: 'repo', provider: 'github', repositoryId: 'acme/shop', targetBranch: 'main', baseCommitSha: 'a'.repeat(40) }],
  };
  const proposal = { id: 'x1', idempotencyKey: 'plan', payloadHash: 'h'.repeat(20), requireEmptyProject: false, status: 'Proposed', proposedBy: 'bot', proposedAt: '2026-12-01T10:00:00Z', knowledgeCount: 2, outlineCount: 0, relationCount: 0, milestoneCount: 0, workItemCount: 0, codebaseTargetCount: 1, payload };

  it('names the repositories without a box to tick, and always sends them along', async () => {
    answers[`${PROJECT}/plan-import-proposals/`] = [proposal];
    answers[`${PROJECT}/plan-import-proposals/x1`] = proposal;
    answers[`POST ${PROJECT}/plan-import-proposals/x1/approve`] = { ...proposal, status: 'Approved', resultMapping: { 'knowledge:one': 'k1' }, declinedRefs: ['knowledge:two', 'codebase:repo'] };
    open(<PlanImportPage />);
    expect(await screen.findByText(/Where its code is: acme\/shop, main at aaaaaaa/)).toBeTruthy();
    expect(screen.getByRole('link', { name: 'Source control' }).getAttribute('href')).toBe('/source-control#repositories');
    expect(screen.getAllByRole('checkbox').map((box) => box.getAttribute('aria-label'))).toEqual(['Approve Fact one', 'Approve Fact two']);
    // Everything is ticked once the proposal is there.
    expect(await screen.findByRole('button', { name: 'Approve and materialize' })).toBeTruthy();

    fireEvent.click(screen.getByRole('checkbox', { name: 'Approve Fact two' }));
    fireEvent.click(screen.getByRole('button', { name: 'Approve selected' }));
    await waitFor(() => expect(bodies('/approve')).toHaveLength(1));
    expect(bodies('/approve')[0]).toMatchObject({ knowledgeRefs: ['one'], codebaseTargetRefs: ['repo'] });
    // A repository somebody retired is not brought back by a plan, and the reader sees that.
    expect(await screen.findByText('Repository: acme/shop at aaaaaaa')).toBeTruthy();
  });
});

describe('Live', () => {
  it('leads from a report to its commit', async () => {
    workspace.current = { ...workspace.current, campaigns: [{ id: 'k1', objective: 'Open the shop', status: 'Active', executionMode: 'Mediated', baselineId: 'b', createdAt: '2026-12-02T10:00:00Z' }] };
    answers[`${PROJECT}/coordination/campaigns`] = workspace.current.campaigns;
    answers[`${PROJECT}/coordination/campaigns/k1/packages`] = [{
      id: 'w1', campaignId: 'k1', key: 'checkout', objective: 'Build checkout', status: 'Available', workItemIds: [],
      latestWorkthrough: { id: 'r1', workPackageId: 'w1', recordedBy: 'bot', kind: 'Succeeded', outcome: 'Done', whatSucceeded: '', blockedReason: null, steps: [], changeSetId: 's1', recordedAt: '2026-12-09T10:00:00Z' },
    }];
    open(<LiveOperationsPage />);
    expect((await screen.findByRole('link', { name: 'See its commit' })).getAttribute('href')).toBe('/source-control#package-w1');
  });
});

describe('Settings', () => {
  it('no longer has GitHub, and sends old links on', async () => {
    function Where() {
      const { pathname, hash } = useLocation();
      return <p>{pathname + hash}</p>;
    }
    const app = <Routes><Route path="/settings" element={<SettingsPage />} /><Route path="*" element={<Where />} /></Routes>;
    open(app, '/settings');
    expect(screen.queryByRole('heading', { name: 'GitHub' })).toBeNull();
    cleanup();
    open(app, '/settings#github');
    expect(await screen.findByText('/source-control#github')).toBeTruthy();
  });
});

describe('a pull request in a few words', () => {
  it('says what matters about it', () => {
    const pull = (over: Partial<PullRequest>) => pullRequestInShort({ number: 42, state: 'Open', tests: 'Passed', ...over } as PullRequest);
    expect([pull({}), pull({ tests: 'Failed' }), pull({ state: 'Draft', tests: 'Running' }), pull({ tests: 'None' }), pull({ state: 'Merged' }), pull({ state: 'Merged', tests: 'Failed' }), pull({ state: 'Closed' })]).toEqual([
      'PR #42, tests pass', 'PR #42, tests failed', 'PR #42, draft, tests are running', 'PR #42, no tests', 'PR #42, merged', 'PR #42, merged, tests failed', 'PR #42, closed without merging',
    ]);
  });
});
