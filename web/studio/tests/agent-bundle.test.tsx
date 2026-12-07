import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { AgentBundle, type Bundle } from '../src/components/AgentBundle';

const apiFetch = vi.hoisted(() => vi.fn());
vi.mock('../src/lib/api', () => ({ apiFetch }));
vi.mock('../src/workspace/WorkspaceContext', () => ({
  useWorkspace: () => ({ tenantId: 't1', project: { id: 'p1' }, live: true }),
}));

const bundle: Bundle = {
  warnings: ['OQ-1 is not answered yet: Full payment or a deposit?'],
  sections: [
    {
      section: 'build', title: 'What to build',
      items: [{ id: 'r', key: 'REQ-1', title: 'Order a cake', typeId: 'requirements.functional', type: 'Functional requirement', revisionNumber: 2, approved: true, connections: [], content: { description: 'A customer can order.' }, answers: [{ question: 'Also on Sundays?', answer: 'No, the bakery is closed.' }] }],
    },
    {
      section: 'checks', title: 'How it is checked',
      items: [{ id: 't', key: 'TC-1', title: 'Free date', typeId: 'verification.test-case', approved: false, connections: ['Free date verifies Order a cake.'], noContentYet: true }],
    },
    {
      section: 'purpose', title: 'Why it exists',
      items: [{ id: 'g', key: 'GOAL-1', title: 'Fewer calls', typeId: 'strategy.goal', approved: true, connections: ['Order a cake contributes to Fewer calls.'] }],
    },
  ],
  technology: ['language.backend: csharp'],
  leftOut: [{ id: 'x', key: 'TC-9', title: 'Long test' }],
  withheld: 2,
};

async function open() {
  render(<MemoryRouter><AgentBundle workItemId="w1" /></MemoryRouter>);
  expect(apiFetch).not.toHaveBeenCalled();
  const details = screen.getByText('What an agent receives').closest('details') as HTMLDetailsElement;
  details.open = true;
  fireEvent(details, new Event('toggle'));
}

describe('what an agent receives', () => {
  afterEach(() => {
    cleanup();
    apiFetch.mockReset();
  });

  it('is fetched when it is opened and shows what is there, what is missing and what is held back', async () => {
    apiFetch.mockResolvedValue(bundle);
    await open();

    expect(await screen.findByText('What to build')).toBeTruthy();
    expect(apiFetch).toHaveBeenCalledWith('/tenants/t1/projects/p1/plan/bundle?workItemId=w1&classification=Internal');
    expect(screen.getByText(/OQ-1 is not answered yet/)).toBeTruthy();
    expect(screen.getByText('nothing written yet')).toBeTruthy();
    expect(screen.getByText('named only')).toBeTruthy();
    expect(screen.getByText(/Also on Sundays\?/).textContent).toContain('No, the bakery is closed.');
    expect(screen.getByText(/2 connected items are classified above this limit/)).toBeTruthy();
    expect(screen.getByText(/TC-9 · Long test/)).toBeTruthy();
    expect(screen.getByText('language.backend: csharp')).toBeTruthy();

    expect(screen.queryByText('A customer can order.')).toBeNull();
    fireEvent.click(screen.getByRole('button', { name: 'Show the content of REQ-1' }));
    expect(screen.getByText('A customer can order.')).toBeTruthy();
  });

  it('shows what an agent with another limit would get', async () => {
    apiFetch.mockResolvedValue({ ...bundle, withheld: null });
    await open();
    await screen.findByText('What to build');
    fireEvent.change(screen.getByRole('combobox'), { target: { value: 'Restricted' } });

    await waitFor(() => expect(apiFetch).toHaveBeenLastCalledWith('/tenants/t1/projects/p1/plan/bundle?workItemId=w1&classification=Restricted'));
    expect(screen.queryByText(/above this limit/)).toBeNull();
  });

  it('says when it could not be loaded', async () => {
    apiFetch.mockRejectedValue(new Error('down'));
    await open();
    expect(await screen.findByRole('alert')).toBeTruthy();
  });
});
