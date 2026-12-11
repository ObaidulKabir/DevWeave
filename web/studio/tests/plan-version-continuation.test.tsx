import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { resetCatalogueCache } from '../src/lib/catalogue';
import { KnowledgePage } from '../src/pages/KnowledgePage';
import { PlanVersionsPage } from '../src/pages/PlanVersionsPage';

const apiFetch = vi.hoisted(() => vi.fn());

vi.mock('../src/lib/api', () => ({ apiFetch }));
vi.mock('../src/lib/usePrincipalLabels', () => ({ usePrincipalLabels: () => (id: string) => id }));

const knowledge = [
  {
    id: 'item-pay',
    key: 'K-02',
    title: 'Charge the card',
    state: 'Approved',
    reviewState: 'Reviewed',
    verificationState: 'Unverified',
    typeId: 'plan.requirement',
    schemaVersion: '1.0',
    currentRevisionId: 'rev-1',
    currentRevisionNumber: 1,
  },
];

vi.mock('../src/workspace/WorkspaceContext', () => ({
  useWorkspace: () => ({
    tenantId: 'tenant-1',
    project: { id: 'project-1', name: 'Checkout', key: 'checkout' },
    live: true,
    busy: false,
    run: async (work: () => Promise<unknown>) => work(),
    refresh: async () => undefined,
    knowledge,
    relationships: [],
    outline: { nodes: [], proposals: [], links: [] },
    workItems: [],
    setKnowledge: () => undefined,
    channels: [],
  }),
}));

const preview = {
  canLock: true,
  items: [{ itemId: 'item-pay', key: 'K-02', title: 'Charge the card', typeId: 'plan.requirement', revisionId: 'rev-locked', revisionNumber: 1 }],
  blockers: [],
  currentPlanVersion: 1,
  nextPlanVersion: 2,
  currentVersion: '1.0',
  advice: {
    suggested: 'Minor',
    why: 'It changes or adds details.',
    choices: [
      { kind: 'Minor', version: '1.1', effects: [] as { workPackageId: string; objective: string; effect: string; why: string }[] },
      { kind: 'Major', version: '2.0', effects: [] as { workPackageId: string; objective: string; effect: string; why: string }[] },
    ],
  },
  drift: {
    hasDrift: false,
    addedKeys: [],
    removedKeys: [],
    changedKeys: [],
    staleWorkLinkKeys: [],
    activeCampaignIdsOnPriorBaselines: [],
  },
};

const planStatus = {
  currentPlanVersion: 1,
  currentBaselineId: 'base-2',
  lockedAt: '2026-12-07T00:00:00Z',
  campaigns: [
    {
      id: 'camp-old',
      baselineId: 'base-1',
      planVersion: 1,
      onCurrentPlan: false,
      status: 'Suspended',
      objective: 'Build version 1',
    },
  ],
  approvedRevisionDrift: [
    {
      itemId: 'item-pay',
      key: 'K-02',
      lockedRevisionId: 'rev-locked',
      approvedRevisionId: 'rev-approved',
      instruction: 'A person locks the next version.',
    },
  ],
};

function planRoutes(path: unknown) {
  const url = typeof path === 'string' ? path : '';
  if (url.endsWith('/baselines/preview')) return Promise.resolve(preview);
  if (url.endsWith('/baselines')) {
    return Promise.resolve([{ id: 'base-1', goal: 'Version 1', planVersion: 1, revisionCount: 1, createdAt: '2026-12-07T00:00:00Z' }]);
  }
  if (url.endsWith('/plan-status')) return Promise.resolve(planStatus);
  if (url.endsWith('/impact-reports')) {
    return Promise.resolve([{
      id: 'report-1',
      analyzedAt: '2026-12-07T01:00:00Z',
      findings: [{ position: 0, itemId: 'item-pay', resourceKind: 'knowledge', disposition: 'Direct', relationPath: '', rule: 'impact-rules-1.1' }],
    }]);
  }
  if (url.includes('/rebase-decisions')) {
    return Promise.resolve([{
      id: 'decision-1',
      workPackageId: 'pkg-free',
      impactReportId: 'report-1',
      kind: 'ContinueUnchanged',
      reason: 'Unchanged.',
      continuationWorkPackageId: 'pkg-next',
      requiresContextRefresh: false,
    }]);
  }
  if (url.includes('/packages')) {
    return Promise.resolve([
      {
        id: 'pkg-free',
        campaignId: 'camp-old',
        baselineId: 'base-1',
        planVersion: 1,
        onCurrentPlan: false,
        key: 'wp-free',
        objective: 'Implement the module',
        status: 'Cancelled',
        canProgress: false,
        blockedReason: 'the work package is Cancelled. The same revisions continue on work package pkg-next.',
        implementsRevisionIds: ['rev-child'],
        workItemIds: [],
        specTopics: [],
        unscoped: false,
        continuationWorkPackageId: 'pkg-next',
      },
      {
        id: 'pkg-changed',
        campaignId: 'camp-old',
        baselineId: 'base-1',
        planVersion: 1,
        onCurrentPlan: false,
        key: 'wp-changed',
        objective: 'Implement the idea',
        status: 'Available',
        canProgress: false,
        blockedReason: 'its campaign is suspended.',
        implementsRevisionIds: ['rev-locked'],
        workItemIds: [],
        specTopics: [],
        unscoped: false,
        revisionDrift: planStatus.approvedRevisionDrift,
      },
    ]);
  }
  return Promise.resolve([]);
}

describe('plan version continuation', () => {
  afterEach(() => cleanup());

  beforeEach(() => {
    preview.drift = {
      hasDrift: false,
      addedKeys: [],
      removedKeys: [],
      changedKeys: [],
      staleWorkLinkKeys: [],
      activeCampaignIdsOnPriorBaselines: [],
    };
    apiFetch.mockImplementation(planRoutes);
  });

  it('shows drift, an identical lock, a continuation, and a decision for stopped work', async () => {
    render(<MemoryRouter><PlanVersionsPage /></MemoryRouter>);

    expect(await screen.findByText(/work the change does not reach goes on/)).toBeTruthy();
    expect(screen.getByText(/Approved and not in the locked plan yet: K-02/)).toBeTruthy();
    expect(screen.getByText(/running work stays in place/)).toBeTruthy();

    screen.getByRole('button', { name: /Build version 1/ }).click();
    expect(await screen.findByText(/It goes on under the newer version/)).toBeTruthy();
    expect(screen.getByText(/Newer approved revision waiting for a lock: K-02/)).toBeTruthy();
    expect(screen.getByText(/1 piece of work goes on with the current plan/)).toBeTruthy();

    // A decision needs a choice and the person's own reason, and says what it means before it is made.
    const stopped = screen.getByRole('listitem', { name: 'Implement the idea' });
    const save = () => within(stopped).getByRole('button', { name: /Save|Drop it/ }) as HTMLButtonElement;
    expect(save().disabled).toBe(true);
    fireEvent.change(within(stopped).getByLabelText('What happens to it'), { target: { value: 'Cancel' } });
    expect(within(stopped).getByText(/closed for good/)).toBeTruthy();
    fireEvent.change(within(stopped).getByLabelText('Why'), { target: { value: 'We sell no cakes by post.' } });
    fireEvent.click(save());
    expect(await screen.findByText(/Saved\. Drop it: Implement the idea/)).toBeTruthy();
    const sent = apiFetch.mock.calls.find(([, init]) => init?.method === 'POST')!;
    expect(sent[0]).toBe('/tenants/tenant-1/projects/project-1/impact-reports/report-1/rebase-decisions');
    expect(JSON.parse(sent[1].body)).toEqual({ workPackageId: 'pkg-changed', kind: 'Cancel', reason: 'We sell no cakes by post.' });

    fireEvent.submit(screen.getByRole('button', { name: 'Lock version 1.1' }).closest('form')!);
    expect(screen.getByRole('dialog').textContent).toContain('No running work is stopped for a decision.');
  });

  it('shows the work of an opened version as it is after a lock moved it on', async () => {
    let locked = false;
    apiFetch.mockImplementation(async (path: unknown, init?: RequestInit) => {
      const url = String(path);
      if (init?.method === 'POST' && url.endsWith('/baselines')) {
        locked = true;
        return { id: 'base-3' };
      }
      if (url.endsWith('/plan-status')) return { ...planStatus, currentBaselineId: locked ? 'base-3' : planStatus.currentBaselineId };
      const answer = await planRoutes(path);
      // What the lock did to the work of the older version.
      return locked && url.endsWith('/campaigns/camp-old/packages')
        ? (answer as { id: string }[]).map((work) => (work.id === 'pkg-changed' ? { ...work, continuationWorkPackageId: 'pkg-later' } : work))
        : answer;
    });
    render(<MemoryRouter><PlanVersionsPage /></MemoryRouter>);
    fireEvent.click(await screen.findByRole('button', { name: /Build version 1/ }));
    await screen.findByText(/Newer approved revision waiting for a lock: K-02/);

    fireEvent.submit((await screen.findByRole('button', { name: 'Lock version 1.1' })).closest('form')!);
    fireEvent.click(within(screen.getByRole('dialog')).getByRole('button', { name: 'Lock version' }));
    await waitFor(() => expect(screen.queryByText(/Newer approved revision waiting for a lock/)).toBeNull());
    expect(screen.getAllByText(/It goes on under the newer version/)).toHaveLength(2);
  });

  it('warns how much work a lock stops', async () => {
    preview.drift = {
      hasDrift: true,
      addedKeys: [],
      removedKeys: [],
      changedKeys: ['K-02'],
      staleWorkLinkKeys: [],
      activeCampaignIdsOnPriorBaselines: ['camp-old'],
    };
    preview.advice.choices[0]!.effects = [{ workPackageId: 'pkg-changed', objective: 'Implement the idea', effect: 'Stops', why: 'K-02 is no longer in the plan.' }];
    render(<MemoryRouter><PlanVersionsPage /></MemoryRouter>);
    expect(await screen.findByText(/Changed:/)).toBeTruthy();
    fireEvent.submit(screen.getByRole('button', { name: 'Lock version 1.1' }).closest('form')!);
    expect(screen.getByRole('dialog').textContent).toContain('1 piece of work stops until you decide about it below. The rest goes on.');
  });
});

describe('schema move on an existing item', () => {
  afterEach(() => cleanup());

  beforeEach(() => {
    Element.prototype.scrollIntoView = () => undefined;
    resetCatalogueCache();
    apiFetch.mockImplementation((path: unknown, init?: { method?: string; body?: string }) => {
      const url = typeof path === 'string' ? path : '';
      if (url === '/schemas/discover') {
        return Promise.resolve([
          { namespace: 'plan.requirement', version: '1.0', isLatest: false },
          { namespace: 'plan.requirement', version: '1.1', isLatest: true },
        ]);
      }
      if (url.endsWith('/revisions') && init?.method === 'POST') {
        return Promise.resolve({ id: 'rev-2', revisionNumber: 2, schemaVersion: '1.1', content: '{"summary":"Pay"}', reason: 'move', recordedAt: '2026-12-08T00:00:00Z' });
      }
      if (url.endsWith('/revisions')) {
        return Promise.resolve([{
          id: 'rev-1',
          revisionNumber: 1,
          schemaVersion: '1.0',
          content: '{"summary":"Pay"}',
          reason: 'first',
          recordedAt: '2026-12-01T00:00:00Z',
          actor: 'owner',
        }]);
      }
      return Promise.resolve([]);
    });
  });

  it('sends a deliberate schema move when the owner checks the newer version', async () => {
    render(<MemoryRouter><KnowledgePage /></MemoryRouter>);
    expect(await screen.findByRole('button', { name: 'Edit this item' })).toBeTruthy();
    screen.getByRole('button', { name: 'Edit this item' }).click();
    const move = await screen.findByLabelText(/Move this item onto schema v1.1/);
    move.click();
    fireEvent.change(screen.getByLabelText('What changed and why'), { target: { value: 'Move onto 1.1' } });
    screen.getByRole('button', { name: 'Save revision' }).click();

    const saved = apiFetch.mock.calls.find((call) => {
      const [path, init] = call as [string, { method?: string; body?: string }?];
      return typeof path === 'string' && path.endsWith('/revisions') && init?.method === 'POST';
    });
    expect(saved).toBeTruthy();
    const body = JSON.parse((saved?.[1] as { body: string }).body);
    expect(body.migrateSchema).toBe(true);
    expect(body.schemaVersion).toBe('1.1');
    expect(body.content).toBe('{"summary":"Pay"}');
  });
});
