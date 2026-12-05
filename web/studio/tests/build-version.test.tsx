import { cleanup, render, screen } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { afterEach, describe, expect, it } from 'vitest';
import { devweaveVersion } from '../build-info.mjs';
import { LandingPage } from '../src/pages/LandingPage';

describe('the DevWeave build version', () => {
  it('is MAJOR.MINOR from the VERSION file and BUILD from the commits on main', () => {
    expect(devweaveVersion({}, () => '1.4', () => '84')).toBe('1.4.84');
  });

  it('uses the version the deploy passes in, since Docker builds have no git', () => {
    expect(devweaveVersion({ VITE_DEVWEAVE_VERSION: '1.4.90' }, () => null, () => null)).toBe('1.4.90');
  });

  it('marks a build without git or a passed-in version as -dev', () => {
    expect(devweaveVersion({}, () => '1.4', () => null)).toBe('1.4.0-dev');
    expect(devweaveVersion({}, () => null, () => null)).toBe('0.0.0-dev');
  });

  it('matches the version this repository builds', () => {
    expect(devweaveVersion({})).toMatch(/^\d+\.\d+\.\d+(-dev)?$/);
  });
});

describe('the landing page', () => {
  afterEach(() => cleanup());

  it('shows which build it is without signing in', () => {
    render(
      <MemoryRouter>
        <LandingPage />
      </MemoryRouter>,
    );
    expect(screen.getByText('DevWeave 1.4.99 · abc1234')).toBeTruthy();
  });
});
