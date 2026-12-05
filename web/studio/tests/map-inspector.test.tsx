import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { MapInspector } from '../src/components/MapInspector';

const apiFetch = vi.hoisted(() => vi.fn());

vi.mock('../src/lib/api', () => ({ apiFetch }));

vi.mock('../src/workspace/WorkspaceContext', () => ({
  useWorkspace: () => ({
    tenantId: 'tenant-1',
    live: true,
    knowledge: [
      {
        id: 'goal-1',
        key: 'G-1',
        title: 'Ship checkout',
        description: 'Customers can pay and receive an order confirmation.',
        state: 'Approved',
        reviewState: 'Approved',
        verificationState: 'Unverified',
        typeId: 'plan.goal',
        schemaVersion: '1.0',
        currentRevisionId: 'rev-1',
        currentRevisionNumber: 2,
      },
      {
        id: 'req-1',
        key: 'FR-1',
        title: 'Confirm payment',
        description: 'The buyer sees a receipt after a successful charge.',
        state: 'Proposed',
        reviewState: 'Pending',
        verificationState: 'Unverified',
        typeId: 'requirements.functional',
        schemaVersion: '1.0',
        currentRevisionNumber: 1,
      },
    ],
    relationships: [
      {
        id: 'rel-1',
        sourceItemId: 'goal-1',
        targetItemId: 'req-1',
        relationTypeCode: 'contains',
        status: 'Active',
      },
    ],
    workItems: [
      {
        id: 'work-1',
        key: 'W-1',
        title: 'Build receipt page',
        description: 'Render the receipt from the charge result.',
        plannedState: 'Ready',
        reportedState: 'NotStarted',
        verificationState: 'Unverified',
        approvalState: 'Pending',
      },
    ],
    outline: {
      nodes: [
        { itemId: 'goal-1', rootItemId: 'goal-1', parentItemId: null, position: 0 },
        { itemId: 'req-1', rootItemId: 'goal-1', parentItemId: 'goal-1', position: 0 },
      ],
      links: [{ id: 'link-1', workItemId: 'work-1', knowledgeItemId: 'goal-1', revisionId: 'rev-1' }],
      proposals: [
        {
          id: 'prop-1',
          parentItemId: 'goal-1',
          key: 'G-1',
          title: 'Ship checkout',
          typeId: 'plan.goal',
          rationale: 'Checkout is the first path a buyer must finish.',
          proposedBy: 'agent',
          status: 'Accepted',
          resolvedItemId: 'goal-1',
        },
      ],
    },
  }),
}));

afterEach(() => {
  cleanup();
  apiFetch.mockReset();
});

function renderInspector(selection: { kind: 'knowledge' | 'relation' | 'work'; id: string } | null, onSelect = vi.fn()) {
  return {
    onSelect,
    ...render(
      <MemoryRouter>
        <MapInspector selection={selection} onSelect={onSelect} onClear={vi.fn()} />
      </MemoryRouter>,
    ),
  };
}

describe('map reading panel', () => {
  it('asks for a card when nothing is selected', () => {
    renderInspector(null);
    expect(screen.getByRole('heading', { name: 'Click a card to read it' })).toBeTruthy();
    expect(screen.getByText(/Its description, the current revision/)).toBeTruthy();
  });

  it('shows the knowledge description, revision, and the items around it', async () => {
    apiFetch.mockResolvedValue([
      {
        id: 'rev-1',
        revisionNumber: 2,
        schemaVersion: '1.0',
        content: JSON.stringify({ statement: 'Payment succeeds and a receipt is shown.' }),
        reason: 'Clarify the receipt',
        recordedAt: '2026-12-01T00:00:00Z',
      },
    ]);
    const { onSelect } = renderInspector({ kind: 'knowledge', id: 'goal-1' });

    expect(screen.getByRole('heading', { name: 'Ship checkout' })).toBeTruthy();
    expect(screen.getByText('Customers can pay and receive an order confirmation.')).toBeTruthy();
    expect(screen.getByText('Checkout is the first path a buyer must finish.')).toBeTruthy();
    expect(screen.getAllByText('The buyer sees a receipt after a successful charge.')).toHaveLength(1);
    expect(screen.getByText('Render the receipt from the charge result.')).toBeTruthy();

    await waitFor(() => {
      expect(screen.getByText('Payment succeeds and a receipt is shown.')).toBeTruthy();
    });

    fireEvent.click(screen.getByRole('button', { name: /FR-1/ }));
    expect(onSelect).toHaveBeenCalledWith({ kind: 'knowledge', id: 'req-1' });
  });
});
