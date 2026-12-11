import { cleanup, fireEvent, render, screen } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { CoordinationPage } from '../src/pages/CoordinationPage';

const answers: Record<string, unknown> = {
  baselines: [
    { id: 'v2', planVersion: 2, goal: 'Sell cakes online', lockedAt: '2026-12-11T09:00:00Z' },
    { id: 'v1', planVersion: 1, goal: 'Sell cakes', lockedAt: '2026-12-01T09:00:00Z' },
  ],
  'plan-status': { currentPlanVersion: 2, campaigns: [] },
  'codebase-targets': [
    { id: 't1', provider: 'github', repositoryId: 'acme/shop', targetBranch: 'main', baseCommitSha: 'abc1234', isPrimary: true },
  ],
};

vi.mock('../src/lib/api', () => ({
  apiFetch: vi.fn(async (url: string) => answers[url.split('/').pop() ?? ''] ?? []),
}));

vi.mock('../src/workspace/WorkspaceContext', () => ({
  useWorkspace: () => ({
    tenantId: 'tenant', project: { id: 'project', key: 'shop', name: 'Shop' }, live: true, busy: false, run: async () => undefined,
    campaigns: [], mcp: null, setCampaigns: () => undefined, refresh: async () => undefined,
  }),
}));

describe('starting a campaign', () => {
  afterEach(() => {
    cleanup();
  });

  it('offers only the current plan version', async () => {
    render(
      <MemoryRouter>
        <CoordinationPage />
      </MemoryRouter>,
    );

    const current = (await screen.findByRole('option', { name: /^v2\.0 \(current\)/ })) as HTMLOptionElement;
    const replaced = screen.getByRole('option', { name: /^v1\.0 \(replaced\)/ }) as HTMLOptionElement;
    expect([current.disabled, replaced.disabled]).toEqual([false, true]);

    const start = screen.getByRole('button', { name: 'Start campaign' }) as HTMLButtonElement;
    expect(start.disabled).toBe(false);

    // A version that was current when the page was opened may have been replaced since.
    fireEvent.change(screen.getByLabelText(/Plan version to build against/), { target: { value: 'v1' } });
    expect(screen.getByText(/Version 1\.0 was replaced by version 2\.0/)).toBeTruthy();
    expect(start.disabled).toBe(true);
  });
});
