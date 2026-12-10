import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { useState } from 'react';
import { MemoryRouter } from 'react-router-dom';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { ApiError } from '../src/lib/api';
import { resetCatalogueCache } from '../src/lib/catalogue';
import type { KnowledgeItem } from '../src/lib/types';
import { KnowledgePage } from '../src/pages/KnowledgePage';

const apiFetch = vi.hoisted(() => vi.fn());
const workspace = vi.hoisted(() => ({ current: {} as Record<string, unknown> }));

vi.mock('../src/lib/api', async () => {
  const actual = await vi.importActual<typeof import('../src/lib/api')>('../src/lib/api');
  return { ...actual, apiFetch };
});
vi.mock('../src/lib/usePrincipalLabels', () => ({ usePrincipalLabels: () => (id: string) => id }));
vi.mock('../src/workspace/WorkspaceContext', () => ({ useWorkspace: () => workspace.current }));

const revision = {
  id: 'rev-1',
  revisionNumber: 1,
  schemaVersion: '1.0',
  content: '{"summary":"Charge the card"}',
  reason: 'first',
  recordedAt: '2026-12-08T00:00:00Z',
  actor: 'owner',
};

function item(overrides: Partial<KnowledgeItem> = {}): KnowledgeItem {
  return {
    id: 'item-1',
    key: 'K-02',
    title: 'Charge the card',
    state: 'Proposed',
    reviewState: 'Pending',
    verificationState: 'Unverified',
    typeId: 'plan.requirement',
    schemaVersion: '1.0',
    currentRevisionId: 'rev-1',
    currentRevisionNumber: 1,
    ...overrides,
  };
}

function Page({ seed }: { seed: KnowledgeItem }) {
  const [knowledge, setKnowledge] = useState([seed]);
  workspace.current = {
    tenantId: 'tenant-1',
    project: { id: 'project-1', name: 'Checkout', key: 'checkout' },
    live: true,
    busy: false,
    refresh: async () => undefined,
    run: async (action: () => Promise<unknown>) => {
      try {
        return await action();
      } catch {
        return undefined;
      }
    },
    knowledge,
    setKnowledge,
    relationships: [],
    outline: { nodes: [], proposals: [], links: [] },
    workItems: [],
    channels: [],
  };
  return (
    <MemoryRouter initialEntries={[`/knowledge?item=${seed.id}`]}>
      <KnowledgePage />
    </MemoryRouter>
  );
}

describe('knowledge approve revision', () => {
  let reviewsFail = false;
  let approveStatus = 0;

  beforeEach(() => {
    reviewsFail = false;
    approveStatus = 0;
    Element.prototype.scrollIntoView = () => undefined;
    resetCatalogueCache();
    apiFetch.mockImplementation((path: unknown, init?: { method?: string; body?: string }) => {
      const url = typeof path === 'string' ? path : '';
      if (url.endsWith('/revisions') && init?.method !== 'POST') {
        return Promise.resolve([revision, { ...revision, id: 'rev-2', revisionNumber: 2, reason: 'updated' }]);
      }
      if (url.endsWith('/reviews')) {
        return reviewsFail ? Promise.reject(new Error('reviews unavailable')) : Promise.resolve([]);
      }
      if (url.endsWith('/approve') && init?.method === 'POST') {
        if (approveStatus === 409) {
          return Promise.reject(new ApiError(409, 'Conflict', url, JSON.stringify({ message: 'Stale review: the revision changed.' })));
        }
        if (approveStatus !== 0) {
          return Promise.reject(new ApiError(approveStatus, 'Not Found', url, ''));
        }
        const body = JSON.parse(init.body ?? '{}') as { revisionId?: string };
        return Promise.resolve(item({ state: 'Approved', reviewState: 'Reviewed', currentRevisionId: body.revisionId }));
      }
      if (url.endsWith('/knowledge/item-1')) {
        return Promise.resolve(item({ currentRevisionId: 'rev-2', currentRevisionNumber: 2 }));
      }
      return Promise.resolve([]);
    });
  });

  afterEach(() => {
    cleanup();
    apiFetch.mockReset();
    resetCatalogueCache();
  });

  it('approves the revision that is on screen and shows that it was saved', async () => {
    render(<Page seed={item()} />);
    fireEvent.change(await screen.findByLabelText(/Comment/), { target: { value: 'Looks right' } });
    fireEvent.click(screen.getByRole('button', { name: 'Approve revision 1' }));
    fireEvent.click(await screen.findByRole('button', { name: 'Approve' }));

    expect(await screen.findByText('Revision 1 approved.')).toBeTruthy();
    expect(screen.queryByRole('dialog')).toBeNull();
    expect(screen.getByText(/Revision 1 is already approved/)).toBeTruthy();
    const saved = apiFetch.mock.calls.find((call) => {
      const [path, init] = call as [string, { method?: string; body?: string }?];
      return path.endsWith('/approve') && init?.method === 'POST';
    });
    expect(JSON.parse((saved?.[1] as { body: string }).body)).toEqual({ revisionId: 'rev-1', comment: 'Looks right' });
  });

  it('keeps an already approved revision from looking like a broken approve button', async () => {
    render(<Page seed={item({ state: 'Approved', reviewState: 'Reviewed' })} />);
    expect(await screen.findByText(/Revision 1 is already approved/)).toBeTruthy();
    expect(screen.queryByRole('button', { name: /Approve revision/ })).toBeNull();
  });

  it('still offers approval when the review history cannot be loaded', async () => {
    reviewsFail = true;
    render(<Page seed={item()} />);
    expect(await screen.findByRole('button', { name: 'Approve revision 1' })).toBeTruthy();
    fireEvent.click(screen.getByRole('tab', { name: /History/ }));
    expect(await screen.findByText(/review history could not be loaded/)).toBeTruthy();
  });

  it('leaves the confirmation open and shows the refusal when the decision is not saved', async () => {
    approveStatus = 404;
    render(<Page seed={item()} />);
    fireEvent.click(await screen.findByRole('button', { name: 'Approve revision 1' }));
    fireEvent.click(await screen.findByRole('button', { name: 'Approve' }));

    expect((await screen.findByRole('dialog')).textContent).toContain('This was not found, or you may not do this here.');
    expect(screen.getAllByText('This was not found, or you may not do this here.').length).toBeGreaterThan(0);
  });

  it('reloads the item when the revision it tried to approve is no longer current', async () => {
    approveStatus = 409;
    render(<Page seed={item()} />);
    fireEvent.click(await screen.findByRole('button', { name: 'Approve revision 1' }));
    fireEvent.click(await screen.findByRole('button', { name: 'Approve' }));

    await waitFor(() => expect(screen.queryByRole('dialog')).toBeNull());
    expect(screen.getByRole('alert').textContent).toContain('Stale review: the revision changed.');
    expect(screen.getByRole('button', { name: 'Approve revision 2' })).toBeTruthy();
    const reloaded = apiFetch.mock.calls.some((call) => {
      const [path, init] = call as [string, { method?: string }?];
      return path.endsWith('/knowledge/item-1') && init?.method !== 'POST';
    });
    expect(reloaded).toBe(true);
  });
});
