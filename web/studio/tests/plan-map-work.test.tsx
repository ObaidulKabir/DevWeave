import { cleanup, fireEvent, render, screen } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { MapInspector } from '../src/components/MapInspector';
import { dependencyOrder, layoutWorkLane, workDependencyPath } from '../src/lib/planMapWork';
import type { Milestone, WorkItem } from '../src/lib/types';

const work = (over: Partial<WorkItem> & Pick<WorkItem, 'id' | 'key'>): WorkItem => ({
  title: over.key,
  plannedState: 'Planned',
  reportedState: 'NotStarted',
  verificationState: 'Unverified',
  approvalState: 'Pending',
  ...over,
});

const milestone = (id: string, key: string, title: string): Milestone => ({ id, key, title, state: 'Planned' });

describe('work on the plan map', () => {
  it('keeps each milestone together and puts a dependency above the work that waits', () => {
    const milestones = [milestone('m1', 'M1', 'First release'), milestone('m2', 'M2', 'Later')];
    const items = [
      work({ id: 'b', key: 'W-2', title: 'Show the receipt', milestoneId: 'm1', dependsOn: ['a'] }),
      work({ id: 'a', key: 'W-1', title: 'Charge the card', milestoneId: 'm1' }),
      work({ id: 'c', key: 'W-3', title: 'Email the receipt', milestoneId: 'm2', dependsOn: ['b'] }),
      work({ id: 'd', key: 'W-4', title: 'Loose note' }),
    ];

    expect(dependencyOrder(items.filter((item) => item.milestoneId === 'm1')).map((item) => item.key)).toEqual(['W-1', 'W-2']);

    const lane = layoutWorkLane(items, milestones, 800, 100, 220, 86);
    const y = (id: string) => lane.nodes.find((node) => node.id === id)!.y;
    const band = (id: string) => lane.bands.find((item) => item.id === id)!;

    expect(y('a')).toBeLessThan(y('b'));
    expect(band('m1').y).toBeLessThan(y('a'));
    expect(y('b')).toBeLessThan(band('m2').y);
    expect(y('c')).toBeGreaterThan(band('m2').y);
    expect(y('d')).toBeGreaterThan(y('c'));
    expect(band('').label).toBe('No milestone');
    expect(lane.nodes.find((node) => node.id === 'b')!.subtitle).toBe('M1 · waits for W-1');
    expect(lane.nodes.find((node) => node.id === 'a')!.subtitle).toBe('M1 · nothing blocks it');
    expect(lane.width).toBeGreaterThan(800 + 220);

    const path = workDependencyPath({ x: 800, y: y('a') }, { x: 800, y: y('b') }, 220, 68);
    expect(path).toContain(`H ${800 + 220 + 40}`);
  });

  it('shows an empty milestone so the band is still on the map', () => {
    const lane = layoutWorkLane([], [milestone('m1', 'M1', 'First release')], 40, 20, 220, 86);
    expect(lane.nodes).toEqual([]);
    expect(lane.bands.map((band) => band.label)).toEqual(['M1 · First release']);
    expect(lane.bands[0].count).toBe(0);
  });
});

const apiFetch = vi.hoisted(() => vi.fn());
vi.mock('../src/lib/api', () => ({ apiFetch }));
vi.mock('../src/workspace/WorkspaceContext', () => ({
  useWorkspace: () => ({
    tenantId: 't1',
    live: true,
    knowledge: [],
    relationships: [],
    milestones: [{ id: 'm1', key: 'M1', title: 'First release', state: 'Planned' }],
    workItems: [
      work({ id: 'a', key: 'W-1', title: 'Charge the card', milestoneId: 'm1' }),
      work({ id: 'b', key: 'W-2', title: 'Show the receipt', milestoneId: 'm1', dependsOn: ['a'], description: 'Render the receipt.' }),
    ],
    outline: { nodes: [], links: [], proposals: [] },
  }),
}));

afterEach(() => cleanup());

describe('reading a work card', () => {
  it('names the milestone, what it waits for, and what it unblocks', () => {
    const onSelect = vi.fn();
    render(
      <MemoryRouter>
        <MapInspector selection={{ kind: 'work', id: 'b' }} onSelect={onSelect} onClear={vi.fn()} />
      </MemoryRouter>,
    );
    expect(screen.getByText('M1 · First release · waits for W-1')).toBeTruthy();
    expect(screen.getByText('Render the receipt.')).toBeTruthy();
    fireEvent.click(screen.getByRole('button', { name: /W-1/ }));
    expect(onSelect).toHaveBeenCalledWith({ kind: 'work', id: 'a' });
  });
});
