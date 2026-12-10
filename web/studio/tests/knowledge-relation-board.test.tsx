import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { KnowledgeRelationBoard } from '../src/components/KnowledgeRelationBoard';
import { resetCatalogueCache, type RelationTypeView } from '../src/lib/catalogue';
import type { KnowledgeItem, Relationship } from '../src/lib/types';

const apiFetch = vi.hoisted(() => vi.fn());
vi.mock('../src/lib/api', () => ({ apiFetch }));
const workspace = vi.hoisted(() => ({ current: {} as Record<string, unknown> }));
vi.mock('../src/workspace/WorkspaceContext', () => ({ useWorkspace: () => workspace.current }));

const item = (id: string, key: string, typeId: string, title: string): KnowledgeItem =>
  ({ id, key, title, typeId, state: 'Approved', reviewState: 'Reviewed' }) as KnowledgeItem;

const supports: RelationTypeView = {
  code: 'supports',
  phrase: 'supports',
  inversePhrase: 'is supported by',
  direction: 'Forward',
  offered: true,
  allowedSourceTypeIds: ['design.decision'],
  allowedTargetTypeIds: ['plan.requirement'],
  details: [],
};

const dependsOn: RelationTypeView = {
  code: 'depends_on',
  phrase: 'depends on',
  inversePhrase: 'is needed by',
  direction: 'Forward',
  offered: true,
  allowedSourceTypeIds: [],
  allowedTargetTypeIds: [],
  details: [],
};

describe('knowledge relation board', () => {
  const refresh = vi.fn(async () => undefined);
  const decision = item('k4', 'K-04', 'design.decision', 'Store the payment');
  const requirement = item('k2', 'K-02', 'plan.requirement', 'Charge the card');

  function open(relationships: Relationship[] = []) {
    resetCatalogueCache();
    workspace.current = {
      tenantId: 't1',
      project: { id: 'p1', name: 'Plan Map Sample' },
      live: true,
      busy: false,
      refresh,
      run: async (action: () => Promise<unknown>) => action(),
      knowledge: [decision, requirement],
      relationships,
    };
    apiFetch.mockImplementation((path: string) => {
      if (String(path).endsWith('/relation-types')) return Promise.resolve([supports, dependsOn]);
      if (String(path).endsWith('/schemas/templates')) return Promise.resolve([]);
      return Promise.resolve({ id: 'new-rel' });
    });
    render(<KnowledgeRelationBoard onOpen={vi.fn()} />);
  }

  afterEach(() => {
    cleanup();
    refresh.mockClear();
    apiFetch.mockReset();
    resetCatalogueCache();
  });

  it('groups knowledge by category and shows a connection on the card', async () => {
    open([
      {
        id: 'rel-1',
        sourceItemId: 'k4',
        targetItemId: 'k2',
        relationTypeCode: 'supports',
        status: 'Active',
      },
    ]);
    const board = screen.getByRole('region', { name: 'Knowledge relation board' });
    expect(board.textContent).toContain('Decisions');
    expect(board.textContent).toContain('Requirements');
    expect(await screen.findByRole('button', { name: /^K-04/ })).toHaveProperty('textContent');
    expect((await screen.findByRole('button', { name: /^K-04/ })).textContent).toContain('supports K-02');
  });

  it('connects two knowledge items when the sentence is chosen', async () => {
    open();
    fireEvent.click(screen.getByRole('button', { name: /^K-04/ }));
    fireEvent.click(screen.getByRole('button', { name: /^K-02/ }));
    const sentence = await screen.findByRole('button', { name: 'Store the payment supports Charge the card' });
    fireEvent.click(sentence);
    await waitFor(() => expect(refresh).toHaveBeenCalled());
    expect(apiFetch).toHaveBeenCalledWith('/tenants/t1/projects/p1/relationships', {
      method: 'POST',
      body: JSON.stringify({
        sourceItemId: 'k4',
        targetItemId: 'k2',
        relationTypeCode: 'supports',
        rationale: null,
        details: null,
        replacesRelationshipId: null,
      }),
    });
  });

  it('lists each kind of line with its count, and keeps one kind in view when it is chosen', async () => {
    open([
      {
        id: 'rel-1',
        sourceItemId: 'k4',
        targetItemId: 'k2',
        relationTypeCode: 'supports',
        status: 'Active',
      },
    ]);
    const legend = await screen.findByRole('group', { name: 'Relation lines' });
    const supportsLines = await within(legend).findByRole('button', { name: /supports/ });
    expect(supportsLines.textContent).toBe('supports1');
    fireEvent.click(supportsLines);
    expect(supportsLines.getAttribute('aria-pressed')).toBe('true');
    fireEvent.click(supportsLines);
    expect(supportsLines.getAttribute('aria-pressed')).toBe('false');
  });

  it('brings a card’s lines forward once the pointer settles, without fading the other cards', async () => {
    open([
      {
        id: 'rel-1',
        sourceItemId: 'k4',
        targetItemId: 'k2',
        relationTypeCode: 'supports',
        status: 'Active',
      },
    ]);
    const card = await screen.findByRole('button', { name: /^K-04/ });
    fireEvent.mouseEnter(card);
    const row = [...card.querySelectorAll('span[title]')].find((span) => span.textContent?.includes('supports K-02'))!;
    expect(row.className).not.toContain('bg-[#eef2f7]');
    await waitFor(() => expect(row.className).toContain('bg-[#eef2f7]'));
    expect(screen.getByRole('button', { name: /^K-02/ }).className).not.toMatch(/opacity-/);
  });

  it('opens both items when a line is clicked', async () => {
    open([
      {
        id: 'rel-1',
        sourceItemId: 'k4',
        targetItemId: 'k2',
        relationTypeCode: 'supports',
        status: 'Active',
      },
    ]);
    const graph = await screen.findByRole('img', { name: 'Store the payment supports Charge the card' });
    const hit = [...graph.querySelectorAll('path')].find((path) => path.querySelector('title')?.textContent === 'Store the payment supports Charge the card');
    fireEvent.click(hit!);
    const existing = await screen.findByRole('region', { name: 'Existing relations' });
    expect(existing.textContent).toContain('Store the payment supports Charge the card');
  });

  it('gives the graph the window in fullscreen, with zoom and fit', () => {
    open();
    fireEvent.click(screen.getByRole('button', { name: 'Fullscreen' }));
    const dialog = screen.getByRole('dialog', { name: 'Knowledge relation board' });
    expect(dialog.textContent).not.toContain('Each column is a category');
    const fit = within(dialog).getByRole('button', { name: 'Fit' });
    expect(fit.getAttribute('aria-pressed')).toBe('true');
    fireEvent.click(within(dialog).getByRole('button', { name: 'Zoom in' }));
    expect(within(dialog).getByRole('group', { name: 'Zoom' }).textContent).toContain('120%');
    expect(fit.getAttribute('aria-pressed')).toBe('false');
    fireEvent.click(fit);
    expect(fit.getAttribute('aria-pressed')).toBe('true');
  });

  it('opens the board across the window and leaves it with Escape', () => {
    open();
    fireEvent.click(screen.getByRole('button', { name: 'Fullscreen' }));
    expect(screen.getByRole('dialog', { name: 'Knowledge relation board' })).toBeTruthy();
    fireEvent.keyDown(window, { key: 'Escape' });
    expect(screen.getByRole('region', { name: 'Knowledge relation board' })).toBeTruthy();
  });

  it('removes the connection that is already there', async () => {
    open([
      {
        id: 'rel-1',
        sourceItemId: 'k4',
        targetItemId: 'k2',
        relationTypeCode: 'supports',
        status: 'Active',
      },
    ]);
    fireEvent.click(await screen.findByRole('button', { name: /^K-04/ }));
    fireEvent.click(screen.getByRole('button', { name: /^K-02/ }));
    const existing = await screen.findByRole('region', { name: 'Existing relations' });
    expect(existing.textContent).toContain('Already connected');
    expect(existing.textContent).toContain('Store the payment supports Charge the card');
    expect(screen.getByRole('img', { name: 'Store the payment supports Charge the card' })).toBeTruthy();
    fireEvent.click(screen.getByRole('button', { name: 'Remove: Store the payment supports Charge the card' }));
    expect(apiFetch).toHaveBeenCalledWith('/tenants/t1/relationships/rel-1/revoke', {
      method: 'POST',
      body: JSON.stringify({ reason: null }),
    });
  });
});
