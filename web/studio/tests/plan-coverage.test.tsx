import { cleanup, fireEvent, render, screen, within } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { WorkOutsidePlanPanel } from '../src/components/WorkOutsidePlanPanel';
import type { PlanCoverage } from '../src/lib/types';
import { TenantAppsPage } from '../src/pages/TenantAppsPage';

const apiFetch = vi.hoisted(() => vi.fn());
const setProjectId = vi.hoisted(() => vi.fn());
vi.mock('../src/lib/api', () => ({ apiFetch, ApiError: class extends Error {} }));
const projects = ['Shop', 'Bakery', 'Cafe', 'Kiosk'].map((name) => ({ id: name.toLowerCase(), name, key: name.toLowerCase() }));
vi.mock('../src/workspace/WorkspaceContext', () => ({
  useWorkspace: () => ({
    tenantId: 't1', project: null, projects, live: true, busy: false, knowledge: [{ id: 'k' }], workItems: [], campaigns: [], channels: [], metrics: [], evidence: [], members: [],
    managesWorkspace: false, run: async () => undefined, refresh: async () => undefined, refreshProjects: async () => undefined, setProjectId,
  }),
}));

const work = (key: string, reason: string) => ({ id: key, key, title: `Build ${key}`, reason });
const rows: PlanCoverage[] = [
  { projectId: 'shop', planVersion: 2, waiting: 3, outside: [] },
  { projectId: 'bakery', planVersion: 0, waiting: 1, outside: [work('W-1', 'NoLockedPlan')] },
  { projectId: 'cafe', planVersion: 1, waiting: 4, outside: [work('W-1', 'NamesNoRequirement'), work('W-2', 'NotInLockedPlan')] },
];

describe('work and the locked plan', () => {
  beforeEach(() => {
    apiFetch.mockReset();
    setProjectId.mockReset();
    apiFetch.mockImplementation(async (path: string) => (path === '/tenants/t1/plan-coverage' ? rows : []));
  });
  afterEach(cleanup);

  it('says for each application whether it has a locked plan that holds its work', async () => {
    render(<MemoryRouter><TenantAppsPage /></MemoryRouter>);
    const none = await screen.findByText('No locked plan');
    const row = (name: string) => within(screen.getByText(name, { selector: 'p' }).closest('li')!);
    expect(row('Shop').getByText('Plan v2.0 locked')).toBeTruthy();
    expect(row('Shop').queryByRole('link', { name: /See which|Lock a plan/ })).toBeNull();
    expect(row('Bakery').getByText('1 piece of work is waiting')).toBeTruthy();
    expect(row('Cafe').getByText('2 of 4 waiting pieces of work are not in it')).toBeTruthy();
    expect(row('Cafe').getByRole('link', { name: /See which/ }).getAttribute('href')).toBe('/plan-versions');
    // Nothing is claimed about an application the server said nothing about.
    expect(row('Kiosk').queryByText(/locked/)).toBeNull();

    fireEvent.click(within(none.closest('li')!).getByRole('link', { name: /Lock a plan/ }));
    expect(setProjectId).toHaveBeenCalledWith('bakery');
  });

  it('lists the work by what has to be done about it', () => {
    const show = (coverage: PlanCoverage | null) => render(<MemoryRouter><WorkOutsidePlanPanel coverage={coverage} /></MemoryRouter>);
    show(rows[2]!);
    const unnamed = within(screen.getByRole('region', { name: 'Does not say what it builds' }));
    expect(unnamed.getByRole('link', { name: /W-1/ }).getAttribute('href')).toBe('/work?item=W-1');
    expect(within(screen.getByRole('region', { name: 'Builds something the locked plan does not hold' })).getByRole('link', { name: /W-2/ })).toBeTruthy();
    cleanup();

    show(rows[0]!);
    expect(screen.getByText('All work that is waiting is in version 2.0.')).toBeTruthy();
    cleanup();
    show(rows[1]!);
    expect(screen.getByText(/No plan is locked yet, and 1 piece of work is waiting/)).toBeTruthy();
    cleanup();
    show(null);
    expect(screen.getByText('Not known yet.')).toBeTruthy();
  });
});
