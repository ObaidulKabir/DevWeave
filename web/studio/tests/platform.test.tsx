import { cleanup, render, screen, waitFor, within } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { troubles, type ProjectFigures } from '../src/lib/platform';
import { PlatformPage } from '../src/pages/PlatformPage';

const apiFetch = vi.hoisted(() => vi.fn());
vi.mock('../src/lib/api', async (original) => ({ ...(await original<typeof import('../src/lib/api')>()), apiFetch }));

const NOW = Date.now();
const ago = (days: number) => new Date(NOW - days * 86_400_000).toISOString();
const project = (over: Partial<ProjectFigures>): ProjectFigures => ({
  tenantId: 't1', projectId: over.name ?? 'p', name: 'Cake shop', planLocked: true, openWork: 0, stuckWork: 0, workToCheck: 0, designToApprove: 0, finishedLast30Days: 0, ...over,
});

afterEach(() => {
  cleanup();
  apiFetch.mockReset();
});

describe('the platform view', () => {
  it('says why a project may not be working, and nothing when nothing shows it', () => {
    expect(troubles(project({}), NOW)).toEqual([]);
    expect(troubles(project({ openWork: 2, agentLastHeardAt: ago(1), oldestWaitingSince: ago(1) }), NOW)).toEqual([]);
    expect(troubles(project({ openWork: 2, stuckWork: 1, oldestWaitingSince: ago(4), agentLastHeardAt: ago(9) }), NOW))
      .toEqual(['1 piece of work is stuck', 'a decision has waited 4 days', 'no agent heard from for 9 days']);
    expect(troubles(project({ openWork: 1 }), NOW)).toEqual(['no agent has ever been heard from']);
  });

  it('lists the projects to look at first, then each tenant, and offers nothing to press', async () => {
    apiFetch.mockImplementation(async (path: string) => path === '/health/ready' ? { status: 'ready', poisoned: 2, outboxLag: 0 } : {
      tenants: [{ id: 't1', name: 'Sweet Ltd', registeredAt: ago(30), members: 2, projects: 2, lastActivityAt: ago(0) }, { id: 't2', name: 'Empty Co', registeredAt: ago(3), members: 1, projects: 0 }],
      projects: [project({ name: 'Cake shop', openWork: 3, stuckWork: 2, agentLastHeardAt: ago(0) }), project({ name: 'Blog' })],
    });
    render(<MemoryRouter><PlatformPage /></MemoryRouter>);
    await waitFor(() => expect(screen.getByRole('list', { name: 'To look at' })).toBeTruthy());
    expect(apiFetch).toHaveBeenCalledWith('/platform/figures');
    const look = within(screen.getByRole('list', { name: 'To look at' })).getAllByRole('listitem');
    expect(look.map((row) => row.textContent)).toEqual(['Cake shop · Sweet Ltd2 pieces of work are stuck.']);
    expect(within(screen.getByRole('table', { name: 'Projects of Sweet Ltd' })).getAllByRole('row')).toHaveLength(3);
    expect(screen.getByText('No projects.')).toBeTruthy();
    expect(screen.queryAllByRole('button')).toEqual([]);
    expect(await screen.findByText(/2 messages cannot be delivered/)).toBeTruthy();
  });

  it('says so when the figures cannot be read', async () => {
    apiFetch.mockRejectedValue(new Error('no'));
    render(<MemoryRouter><PlatformPage /></MemoryRouter>);
    expect((await screen.findByRole('alert')).textContent).toContain('could not be read');
  });
});
