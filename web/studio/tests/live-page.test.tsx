import { act, cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import type { HistoryEntry, Lease, Runtime, WorkItem, WorkPackageStatus } from '../src/lib/types';
import { inLanes, progressSteps, whoDoesWhat, type LiveFacts } from '../src/lib/whoDoesWhat';
import { LiveOperationsPage } from '../src/pages/LiveOperationsPage';

const apiFetch = vi.hoisted(() => vi.fn());
const workspace = vi.hoisted(() => ({ current: {} as Record<string, unknown> }));
vi.mock('../src/lib/api', async (original) => ({ ...(await original<typeof import('../src/lib/api')>()), apiFetch }));
vi.mock('../src/auth/AuthContext', () => ({ useAuth: () => ({ principalId: 'me' }) }));
vi.mock('../src/workspace/WorkspaceContext', () => ({ useWorkspace: () => workspace.current }));

const NOW = Date.now();
const ago = (minutes: number) => new Date(NOW - minutes * 60_000).toISOString();
const names: Record<string, string> = { b1: 'Builder one (agent)', b2: 'Builder two (agent)', t: 'Tester (agent)', me: 'You' };
const nameOf = (id?: string | null) => names[id ?? ''] ?? 'A project member';

const runtime = (principalId: string, seen = 1, over: Partial<Runtime> = {}): Runtime => ({ id: `run-${principalId}`, principalId, runtimeClass: 'laptop', status: 'Connected', lastHeartbeatAt: ago(seen), ...over });
const lease = (who: string, work: string, files: string, over: Partial<Lease> = {}): Lease => ({ id: `${who}-${work}-${files}`, workPackageId: work, runtimeId: `run-${who}`, resourceScope: files, fence: 1, state: 'Active', createdAt: ago(40), expiresAt: ago(-60), ...over });
const pack = (id: string, over = {}) => ({ id, campaignId: 'k', objective: `Build ${id}`, status: 'Available', canProgress: true, workItemIds: [], version: '1.1', ...over }) as unknown as WorkPackageStatus;
const item = (key: string, who: string, over = {}) => ({ id: key, key, title: `Make ${key}`, plannedState: 'Ready', reportedState: 'InProgress', verificationState: 'Unverified', approvalState: 'Pending', reportedBy: who, updatedAt: ago(5), claim: { state: 'Held', holderId: who, expectedFinishBy: ago(-30), reclaimCount: 0 }, ...over }) as unknown as WorkItem;
let step = 0;
const did = (actorId: string, action: string, subject: string, minutes: number, detail: string | null = null): HistoryEntry =>
  ({ id: `h${step++}`, at: ago(minutes), actorId, actor: names[actorId]?.replace(' (agent)', '') ?? 'Jane', byAgent: actorId !== 'jane', action, subject, detail });
const facts = (over: Partial<LiveFacts>): LiveFacts => ({ runtimes: [], stopped: new Set(), leases: [], packages: [], workItems: [], history: [], nameOf, ...over });
const one = (over: Partial<LiveFacts>, id: string) => whoDoesWhat(facts(over), NOW).find((actor) => actor.id === id)!;

describe('who does what', () => {
  it('shows claimed work with the time its agent promised, from when it really started', () => {
    const history = [did('b1', 'work.reported.inprogress', 'W-1 Make W-1', 10, 'Still at it'), did('b1', 'work.reported.inprogress', 'W-1 Make W-1', 50)];
    const actor = one({ runtimes: [runtime('b1')], workItems: [item('W-1', 'b1')], history }, 'b1');
    expect([actor.name, actor.byAgent, actor.state, actor.presence]).toEqual(['Builder one', true, 'working', 'Online']);
    expect(Math.round((NOW - actor.jobs[0]!.from) / 60_000)).toBe(50);
    expect(actor.jobs[0]!.untilWords).toMatch(/^Expects to finish /);
    expect(actor.past).toEqual([]);
    expect([...progressSteps(history)]).toEqual([history[0]!.id]);
  });

  it('shows files in hand, as one job when they belong to the work that was claimed', () => {
    const shared = { runtimes: [runtime('b1')], leases: [lease('b1', 'cart', 'src/Cart'), lease('b1', 'cart', 'tests/Cart')] };
    const alone = one({ ...shared, packages: [pack('cart', { planNote: 'K-2 changed.' })] }, 'b1');
    expect(alone.jobs.map((job) => [job.title, job.files, job.version, job.note])).toEqual([['Build cart', 'src/Cart, tests/Cart', '1.1', 'K-2 changed.']]);
    const claimed = one({ ...shared, packages: [pack('cart', { workItemIds: ['W-1'] })], workItems: [item('W-1', 'b1')] }, 'b1');
    expect(claimed.jobs.map((job) => [job.title, job.files])).toEqual([['Make W-1', 'src/Cart, tests/Cart']]);
  });

  it('says who is stuck, waiting or late, and why', () => {
    const stuck = one({ workItems: [item('W-1', 't', { reportedState: 'Blocked', claim: { state: 'None', reclaimCount: 0 } })], history: [did('t', 'work.reported.blocked', 'W-1 Make W-1', 5, 'It needs a test card.'), did('t', 'work.reported.inprogress', 'W-1 Make W-1', 60)] }, 't');
    expect([stuck.state, stuck.jobs[0]!.why, stuck.past, Math.round((NOW - stuck.jobs[0]!.from) / 60_000)]).toEqual(['stuck', 'It needs a test card.', [], 60]);
    const reading = { runtimes: [runtime('b1')], leases: [lease('b1', 'cart', 'src')] };
    const waiting = one({ ...reading, packages: [pack('cart', { canProgress: false, blockedReason: 'its design was not read again. Say with confirm_design_read what changed.' })] }, 'b1');
    expect([waiting.state, waiting.jobs[0]!.why]).toEqual(['waiting', 'What it builds changed. It reads the new text first.']);
    const report = (minutes: number) => one({ ...reading, packages: [pack('cart', { latestWorkthrough: { kind: 'Blocked', outcome: 'x', blockedReason: 'No access.', recordedAt: ago(minutes) } })] }, 'b1').state;
    // A report from before it took the work again is about an earlier try.
    expect([report(10), report(90)]).toEqual(['stuck', 'working']);
    const late = one({ workItems: [item('W-1', 'b1', { claim: { state: 'Overdue', holderId: 'b1', overdueMinutes: 20, reclaimCount: 0 } })] }, 'b1');
    expect([late.state, late.jobs[0]!.why]).toEqual(['late', '20 minutes past the promised time']);
  });

  it('never shows a quiet agent as busy, and puts who needs help first', () => {
    const actors = whoDoesWhat(facts({
      runtimes: [runtime('b1', 1), runtime('b2', 120), runtime('t', 1), runtime('old', 60 * 72)], stopped: new Set(['t']),
      workItems: [item('W-9', 'jane', { reportedState: 'Blocked', claim: undefined })], history: [did('jane', 'work.reported.blocked', 'W-9 Make W-9', 3, 'Help.')],
    }), NOW);
    expect(actors.map((actor) => [actor.name, actor.state, actor.presence])).toEqual([
      ['Jane', 'stuck', null], ['Builder one', 'free', 'Online'], ['Tester', 'stopped', 'Online'], ['Builder two', 'away', 'Last seen 2 hours ago'],
    ]);
  });

  it('calls work quiet when nothing was heard for half an hour', () => {
    const after = (minutes: number, history: HistoryEntry[] = []) => one({ runtimes: [runtime('b1', minutes)], leases: [lease('b1', 'cart', 'src')], packages: [pack('cart')], history }, 'b1');
    expect([after(20).state, after(45).state, after(45).jobs[0]!.why]).toEqual(['working', 'quiet', 'Nothing heard from it for 45 minutes']);
    expect(after(45, [did('b1', 'change_set.recorded', 'Build cart', 5)]).state).toBe('working');
  });

  it('pairs each start with its end, and lays overlapping bars below each other', () => {
    const past = one({ history: [
      did('b1', 'work.reported.completed', 'W-1 Make W-1', 60), did('b1', 'lease.released', 'Build menu', 80), did('b1', 'work.reported.inprogress', 'W-1 Make W-1', 90), did('b1', 'lease.taken', 'Build menu', 120),
    ] }, 'b1').past;
    expect(past.map((bar) => [bar.title, bar.ended, Math.round((bar.until - bar.from) / 60_000)])).toEqual([['Build menu', 'let go', 40], ['Make W-1', 'done', 30]]);
    expect(inLanes(past).map(({ bar, lane }) => [bar.title, lane])).toEqual([['Build menu', 0], ['Make W-1', 1]]);
    expect(inLanes([{ from: 0, until: 1 }, { from: 1, until: 2 }]).map(({ lane }) => lane)).toEqual([0, 0]);
  });
});

describe('the Live page', () => {
  const P = '/tenants/t1/projects/p1';
  let answers: Record<string, unknown>;
  beforeEach(() => {
    workspace.current = { tenantId: 't1', project: { id: 'p1', name: 'Shop', key: 'shop' }, live: true, members: [] };
    answers = {
      '/tenants/t1/agents': [{ id: 'b1', alias: 'Builder one', email: 'a@x' }, { id: 't', alias: 'Tester', email: 'b@x' }],
      [`${P}/coordination/campaigns`]: [{ id: 'k', status: 'Active' }, { id: 'done', status: 'Completed' }],
      [`${P}/coordination/campaigns/k/packages`]: [pack('cart')],
      [`${P}/coordination/plan-status`]: { currentPlanVersion: 2, currentVersion: '1.1', campaigns: [] },
      [`${P}/coordination/runtimes`]: [runtime('b1'), runtime('t')],
      [`${P}/coordination/leases`]: [lease('b1', 'cart', 'src/Cart')],
      [`${P}/work-items`]: [item('W-9', 't', { reportedState: 'Blocked', claim: undefined })],
      [`${P}/history?limit=200`]: [did('t', 'work.reported.blocked', 'W-9 Make W-9', 2, 'It needs a test card.'), did('b1', 'change_set.recorded', 'Build cart', 6, 'Commit 4f1c2d3')],
      [`${P}/coordination/channels`]: [{ id: 'c', sequenceHighWatermark: 1 }, { id: 'empty', sequenceHighWatermark: 0 }],
      [`${P}/coordination/channels/c/messages?afterSequence=0&limit=20`]: { items: [{ id: 'm', senderId: 'b1', createdAt: ago(1), messageType: 'note', allowedMetadataJson: '{"text":"The cart is nearly done."}' }] },
    };
    apiFetch.mockReset();
    apiFetch.mockImplementation(async (path: string) => {
      if (path in answers) return answers[path];
      throw new Error(`404 ${path}`);
    });
  });
  afterEach(() => {
    cleanup();
    vi.useRealTimers();
  });
  const show = () => render(<MemoryRouter><LiveOperationsPage /></MemoryRouter>);

  it('shows everybody on a row, who needs help, and the steps in words', async () => {
    answers[`${P}/coordination/stops`] = [];
    show();
    const help = within(await screen.findByRole('list', { name: 'Needs you' }));
    expect(help.getByText(/is stuck on “Make W-9”: It needs a test card\./)).toBeTruthy();
    expect(help.getByRole('link', { name: 'Help it on' }).getAttribute('href')).toBe('/work?item=W-9');
    expect(screen.getByLabelText('How many').textContent).toBe('1 stuck1 working');
    expect(screen.getByText('Plan v1.1')).toBeTruthy();
    expect(screen.queryByRole('alert')).toBeNull();

    // The first one is chosen by itself. Choosing another shows that one.
    expect(screen.getByRole('region', { name: 'What Tester is doing' })).toBeTruthy();
    fireEvent.click(screen.getByRole('button', { name: /^Builder one/ }));
    const detail = within(screen.getByRole('region', { name: 'What Builder one is doing' }));
    expect(detail.getByText('src/Cart')).toBeTruthy();
    expect(detail.getByText(/Last step: recorded a commit for/)).toBeTruthy();
    expect(screen.getByRole('button', { name: /^Builder one/ }).getAttribute('aria-pressed')).toBe('true');

    expect(screen.getByText('The cart is nearly done.')).toBeTruthy();
    expect(screen.getByRole('link', { name: 'See its commit' }).getAttribute('href')).toBe('/source-control#package-cart');
    expect(apiFetch.mock.calls.some(([path]) => String(path).includes('/campaigns/done/'))).toBe(false);
  });

  it('asks again by itself, but not while nobody looks at it', async () => {
    vi.useFakeTimers({ shouldAdvanceTime: true });
    show();
    await screen.findByRole('button', { name: /^Builder one/ });
    const reads = () => apiFetch.mock.calls.filter(([path]) => path === `${P}/coordination/leases`).length;
    const before = reads();
    await act(async () => { await vi.advanceTimersByTimeAsync(5100); });
    expect(reads()).toBe(before + 1);

    const hidden = vi.spyOn(document, 'hidden', 'get').mockReturnValue(true);
    await act(async () => { await vi.advanceTimersByTimeAsync(20_000); });
    expect(reads()).toBe(before + 1);
    hidden.mockRestore();
    await act(async () => { document.dispatchEvent(new Event('visibilitychange')); });
    await waitFor(() => expect(reads()).toBe(before + 2));
  });

  it('says so when a part could not be read, and when nobody works yet', async () => {
    show();
    expect((await screen.findByRole('alert')).textContent).toContain('may be incomplete');
    cleanup();
    for (const path of Object.keys(answers)) answers[path] = [];
    answers[`${P}/coordination/stops`] = [];
    answers[`${P}/coordination/plan-status`] = null;
    show();
    expect(await screen.findByText(/Nobody has started anything yet/)).toBeTruthy();
    expect(screen.queryByRole('alert')).toBeNull();
  });
});
