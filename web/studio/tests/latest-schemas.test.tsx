import { describe, expect, it } from 'vitest';
import { latestPerType } from '../src/lib/useActiveSchemas';

describe('latestPerType', () => {
  it('offers only the newest version of each type for new items', () => {
    const offered = latestPerType([
      { namespace: 'requirements.functional', version: '1.0', isLatest: false },
      { namespace: 'requirements.functional', version: '1.1', isLatest: true },
      { namespace: 'doc.note', version: '1.0', isLatest: true },
    ]);
    expect(offered).toEqual([
      { namespace: 'requirements.functional', version: '1.1', isLatest: true },
      { namespace: 'doc.note', version: '1.0', isLatest: true },
    ]);
  });

  it('compares versions numerically when the server does not flag them', () => {
    const offered = latestPerType([
      { namespace: 'governance.risk', version: '1.9' },
      { namespace: 'governance.risk', version: '1.10' },
    ]);
    expect(offered).toEqual([{ namespace: 'governance.risk', version: '1.10' }]);
  });
});
