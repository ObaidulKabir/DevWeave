import { cleanup, render, screen } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { RelationGuide, endpointRule } from '../src/components/RelationGuide';
import { resetCatalogueCache } from '../src/lib/catalogue';

const apiFetch = vi.hoisted(() => vi.fn());
vi.mock('../src/lib/api', () => ({ apiFetch }));

const names = new Map([
  ['architecture.component', 'Component'],
  ['requirements.functional', 'Functional requirement'],
]);

describe('the relation guide', () => {
  beforeEach(() => resetCatalogueCache());
  afterEach(() => {
    cleanup();
    apiFetch.mockReset();
  });

  it('says what a relation may connect by the names people see, not the earlier plan.* ones', () => {
    expect(endpointRule({ code: 'satisfies', allowedSourceTypeIds: ['architecture.component', 'plan.module'], allowedTargetTypeIds: ['requirements.functional', 'plan.requirement'] }, names))
      .toBe('From component to functional requirement.');
    expect(endpointRule({ code: 'references', allowedSourceTypeIds: [], allowedTargetTypeIds: [] }, names)).toBe('Between any two items.');
    expect(endpointRule({ code: 'refines', withinFamily: true }, names)).toMatch(/same family/);
  });

  it('groups the relations a design can use and leaves out the ones kept only for existing designs', async () => {
    apiFetch.mockImplementation((path: string) =>
      Promise.resolve(
        path === '/relation-types'
          ? [
              { code: 'verifies', phrase: 'verifies', inversePhrase: 'is verified by', meaning: 'A test checks that this is met.', group: 'Verification and lifecycle', allowedSourceTypeIds: ['verification.test-case'], allowedTargetTypeIds: [], offered: true },
              { code: 'approved_by', phrase: 'was approved by', inversePhrase: 'approved', meaning: 'Who approved it.', group: 'General', offered: false },
              { code: 'supports', phrase: 'supports', inversePhrase: null, offered: true },
            ]
          : [],
      ),
    );
    render(<RelationGuide />);

    expect(await screen.findByText('Verification and lifecycle')).toBeTruthy();
    expect(screen.getByText(/A test checks that this is met\./)).toBeTruthy();
    expect(screen.getByText('Added by this installation')).toBeTruthy();
    expect(screen.queryByText('General')).toBeNull();
  });
});
