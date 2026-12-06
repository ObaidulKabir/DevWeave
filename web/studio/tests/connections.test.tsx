import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { KnowledgeConnections } from '../src/components/KnowledgeConnections';
import { RelationProposalsPanel } from '../src/components/RelationProposalsPanel';
import { resetCatalogueCache, type RelationTypeView } from '../src/lib/catalogue';
import { describeDetails, optionKey, relationOptions } from '../src/lib/relations';
import type { KnowledgeItem, Relationship } from '../src/lib/types';

const apiFetch = vi.hoisted(() => vi.fn());
vi.mock('../src/lib/api', () => ({ apiFetch }));

const workspace = vi.hoisted(() => ({ current: {} as Record<string, unknown> }));
vi.mock('../src/workspace/WorkspaceContext', () => ({ useWorkspace: () => workspace.current }));

const item = (id: string, typeId: string, title: string) => ({ id, key: id.toUpperCase(), title, typeId }) as unknown as KnowledgeItem;
const service = item('cmp-1', 'architecture.component', 'Order service');
const payments = item('int-1', 'architecture.interface', 'Payments API');
const order = item('ent-1', 'domain.entity', 'Order');
const address = item('ent-2', 'domain.entity', 'Address');

const types: RelationTypeView[] = [
  {
    code: 'uses', phrase: 'uses', inversePhrase: 'is used by', meaning: 'Calls it while running.', direction: 'Forward', offered: true,
    allowedSourceTypeIds: ['architecture.component'], allowedTargetTypeIds: ['architecture.interface', 'architecture.component'],
    details: [
      { name: 'purpose', label: 'What for', help: 'Why it calls the other one.', input: 'text', required: false },
      { name: 'mode', label: 'Kind of call', help: '', input: 'choice', required: false, choices: ['sync', 'async'] },
    ],
  },
  {
    code: 'writes', phrase: 'writes', inversePhrase: 'is written by', direction: 'Forward', offered: true,
    allowedSourceTypeIds: ['architecture.component'], allowedTargetTypeIds: ['domain.entity'],
    details: [{ name: 'operations', label: 'What it does to the data', help: '', input: 'list', required: false, choices: ['create', 'update', 'delete'] }],
  },
  { code: 'associates_with', phrase: 'is associated with', inversePhrase: 'is associated with', direction: 'Bidirectional', offered: true, allowedSourceTypeIds: ['domain.entity'], allowedTargetTypeIds: ['domain.entity'], details: [] },
  { code: 'depends_on', phrase: 'depends on', inversePhrase: 'is needed by', direction: 'Forward', offered: true, allowedSourceTypeIds: [], allowedTargetTypeIds: [], details: [] },
  { code: 'approved_by', phrase: 'was approved by', inversePhrase: 'approved', direction: 'Forward', offered: false, allowedSourceTypeIds: [], allowedTargetTypeIds: [], details: [] },
];

const edge = (over: Partial<Relationship>): Relationship => ({
  id: 'rel-1', sourceItemId: service.id, targetItemId: payments.id, relationTypeCode: 'uses', status: 'Active', ...over,
});
const keys = (a: KnowledgeItem, b: KnowledgeItem, edges: Relationship[] = [], changing?: Relationship) =>
  relationOptions(types, a, b, edges, changing).map(optionKey);

const refresh = vi.fn(async () => undefined);
function openWith(relationships: Relationship[]) {
  workspace.current = {
    tenantId: 't1', project: { id: 'p1' }, live: true, busy: false, refresh, relationships,
    knowledge: [service, payments, order, address],
    run: async (action: () => Promise<unknown>) => action().catch(() => undefined),
  };
}
const posted = (path: string) => {
  const call = apiFetch.mock.calls.find(([url, init]) => url === path && init?.method === 'POST');
  return call ? JSON.parse(call[1].body) : null;
};

beforeEach(() => {
  resetCatalogueCache();
  refresh.mockClear();
  apiFetch.mockImplementation((path: string) => Promise.resolve(path === '/relation-types' ? types : path === '/schemas/templates' ? [] : { id: 'new' }));
});
afterEach(() => {
  cleanup();
  apiFetch.mockReset();
});

describe('which relations can connect two items', () => {
  it('offers both directions, the specific ones first, and leaves out retired relations', () => {
    expect(keys(service, payments)).toEqual(['uses:out', 'depends_on:out', 'depends_on:in']);
    expect(keys(payments, service)).toEqual(['uses:in', 'depends_on:out', 'depends_on:in']);
  });

  it('leaves out what is already recorded, except on the relation being changed', () => {
    const recorded = edge({});
    expect(keys(service, payments, [recorded])).not.toContain('uses:out');
    expect(keys(service, payments, [recorded], recorded)).toContain('uses:out');
    expect(keys(service, payments, [edge({ status: 'Revoked' })])).toContain('uses:out');
  });

  it('lets two entities be linked more than once and keeps which one comes first when that is changed', () => {
    const link = edge({ sourceItemId: address.id, targetItemId: order.id, relationTypeCode: 'associates_with' });
    expect(keys(order, address, [link])).toContain('associates_with:out');
    expect(keys(order, address, [link], link)).toContain('associates_with:in');
    expect(keys(order, order)).toEqual(['associates_with:out']);
    expect(keys(service, service)).toEqual([]);
  });

  it('reads details in one line in the order the relation lists them', () => {
    expect(describeDetails('uses', { mode: 'async', purpose: 'Takes the payment' }, types)).toBe('What for: Takes the payment; Kind of call: async');
    expect(describeDetails('writes', { operations: ['create', 'update'] }, types)).toBe('What it does to the data: create, update');
    expect(describeDetails('uses', null, types)).toBeNull();
  });
});

describe('connecting an item', () => {
  const show = (of: KnowledgeItem) => render(<MemoryRouter><KnowledgeConnections item={of} /></MemoryRouter>);

  it('asks which item, then how, and records the sentence with its details and reason', async () => {
    openWith([]);
    show(service);
    expect(screen.getByText('Not connected to anything yet.')).toBeTruthy();
    const start = screen.getByRole('button', { name: 'Connect to another item' }) as HTMLButtonElement;
    await waitFor(() => expect(start.disabled).toBe(false));
    fireEvent.click(start);

    const form = screen.getByRole('form', { name: 'Connect to another item' });
    expect((within(form).getByRole('button', { name: 'Connect' }) as HTMLButtonElement).disabled).toBe(true);
    fireEvent.change(within(form).getByLabelText('Which item?'), { target: { value: payments.id } });
    // The general relations stay out of the way until they are asked for.
    expect(within(form).getAllByRole('radio')).toHaveLength(1);
    fireEvent.click(within(form).getByRole('button', { name: /Show the general ones \(2\)/ }));
    expect(within(form).getByRole('radio', { name: /Order service is needed by Payments API/ })).toBeTruthy();

    fireEvent.click(within(form).getByRole('radio', { name: /Order service uses Payments API/ }));
    fireEvent.change(within(form).getByLabelText('What for'), { target: { value: 'Takes the card payment' } });
    fireEvent.click(within(form).getByRole('radio', { name: 'async' }));
    fireEvent.change(within(form).getByLabelText(/^Why\?/), { target: { value: ' The checkout needs it. ' } });
    fireEvent.click(within(form).getByRole('button', { name: 'Connect' }));

    await waitFor(() => expect(refresh).toHaveBeenCalled());
    expect(posted('/tenants/t1/projects/p1/relationships')).toEqual({
      sourceItemId: service.id, targetItemId: payments.id, relationTypeCode: 'uses', rationale: 'The checkout needs it.',
      details: { purpose: 'Takes the card payment', mode: 'async' }, replacesRelationshipId: null,
    });
    expect(screen.queryByRole('form')).toBeNull();
  });

  it('records the other item as the source when the sentence reads the other way, and ticks several choices', async () => {
    openWith([]);
    show(order);
    const start = screen.getByRole('button', { name: 'Connect to another item' }) as HTMLButtonElement;
    await waitFor(() => expect(start.disabled).toBe(false));
    fireEvent.click(start);
    fireEvent.change(screen.getByLabelText('Which item?'), { target: { value: service.id } });
    fireEvent.click(screen.getByRole('radio', { name: /Order is written by Order service/ }));
    fireEvent.click(screen.getByRole('checkbox', { name: 'update' }));
    fireEvent.click(screen.getByRole('checkbox', { name: 'create' }));
    fireEvent.click(screen.getByRole('button', { name: 'Connect' }));

    await waitFor(() => expect(refresh).toHaveBeenCalled());
    expect(posted('/tenants/t1/projects/p1/relationships')).toMatchObject({
      sourceItemId: service.id, targetItemId: order.id, relationTypeCode: 'writes', rationale: null, details: { operations: ['create', 'update'] },
    });
  });

  it('corrects a connection by replacing it, starting from what it says now', async () => {
    openWith([edge({ rationale: 'The checkout needs it.', details: { mode: 'sync', purpose: 'Takes the card payment' } })]);
    show(payments);
    expect(await screen.findByText('What for: Takes the card payment; Kind of call: sync')).toBeTruthy();
    expect(screen.getByText('Because: The checkout needs it.')).toBeTruthy();
    fireEvent.click(screen.getByRole('button', { name: /^Change the connection to/ }));

    expect(screen.getByRole('radio', { name: /Payments API is used by Order service/ })).toHaveProperty('checked', true);
    fireEvent.click(screen.getByRole('radio', { name: 'async' }));
    fireEvent.click(screen.getByRole('button', { name: 'Save the change' }));

    await waitFor(() => expect(refresh).toHaveBeenCalled());
    expect(posted('/tenants/t1/projects/p1/relationships')).toMatchObject({
      sourceItemId: service.id, targetItemId: payments.id, relationTypeCode: 'uses', rationale: 'The checkout needs it.',
      details: { mode: 'async', purpose: 'Takes the card payment' }, replacesRelationshipId: 'rel-1',
    });
  });

  it('removes a connection only after asking, with the reason', async () => {
    openWith([edge({})]);
    show(service);
    fireEvent.click(await screen.findByRole('button', { name: /^Remove the connection to/ }));
    expect(apiFetch.mock.calls.some(([path]) => String(path).includes('revoke'))).toBe(false);
    fireEvent.change(screen.getByLabelText(/Why is the connection/), { target: { value: 'Another service pays' } });
    fireEvent.click(screen.getByRole('button', { name: 'Remove connection' }));

    await waitFor(() => expect(refresh).toHaveBeenCalled());
    expect(posted('/tenants/t1/relationships/rel-1/revoke')).toEqual({ reason: 'Another service pays' });
  });
});

describe('relations proposed by agents', () => {
  const base = '/tenants/t1/projects/p1/plan/relation-proposals';
  const proposal = (id: string, over: Record<string, unknown> = {}) => ({
    id, relationTypeCode: 'uses', reads: 'Order service uses Payments API', sourceItemId: service.id, sourceKey: 'CMP-1', targetItemId: payments.id,
    targetKey: 'INT-1', rationale: 'It takes the payment.', details: { mode: 'async' }, replaces: null, status: 'Proposed', ...over,
  });
  function list(proposals: unknown[]) {
    apiFetch.mockImplementation((path: string) =>
      Promise.resolve(path === '/relation-types' ? types : path === base ? proposals : { status: 'Accepted' }));
  }
  const show = () => render(<MemoryRouter><RelationProposalsPanel /></MemoryRouter>);

  it('shows what the design would say, why, and what it would say instead of', async () => {
    openWith([]);
    list([
      proposal('a', { replaces: { id: 'rel-1', relationTypeCode: 'uses', reads: 'Order service uses Payments API', details: { mode: 'sync' }, status: 'Active' } }),
      proposal('b', { status: 'Rejected' }),
    ]);
    show();

    expect(await screen.findByText('Relations proposed by agents (1)')).toBeTruthy();
    expect(screen.getByText('Because: It takes the payment.')).toBeTruthy();
    expect(await screen.findByText('Kind of call: async')).toBeTruthy();
    expect(screen.getByText('Instead of: Order service uses Payments API (Kind of call: sync)')).toBeTruthy();
    expect(screen.queryByRole('button', { name: /Accept all/ })).toBeNull();

    fireEvent.change(screen.getByLabelText(/^Note/), { target: { value: 'Right' } });
    fireEvent.click(screen.getByRole('button', { name: /^Accept:/ }));
    await waitFor(() => expect(refresh).toHaveBeenCalled());
    expect(posted(`${base}/a/decide`)).toEqual({ accept: true, note: 'Right' });
  });

  it('accepts all of them at once but leaves out one whose relation is gone', async () => {
    openWith([]);
    list([
      proposal('a'),
      proposal('b', { relationTypeCode: 'depends_on', details: null }),
      proposal('c', { replaces: { id: 'rel-9', relationTypeCode: 'uses', reads: 'x', status: 'Revoked' } }),
    ]);
    show();
    fireEvent.click(await screen.findByRole('button', { name: 'Accept all 2' }));

    await waitFor(() => expect(refresh).toHaveBeenCalled());
    expect(posted(`${base}/a/decide`)).toEqual({ accept: true, note: null });
    expect(posted(`${base}/b/decide`)).toEqual({ accept: true, note: null });
    expect(posted(`${base}/c/decide`)).toBeNull();
    expect((screen.getAllByRole('button', { name: /^Accept:/ })[2] as HTMLButtonElement).disabled).toBe(true);
  });
});
