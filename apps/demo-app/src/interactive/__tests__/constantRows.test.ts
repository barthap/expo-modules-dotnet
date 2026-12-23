import { describe, expect, it } from 'vitest';

import { constantRows } from '../constantRows';

describe('constantRows', () => {
  it('shows each value, so that a missing value and null differ', () => {
    expect(constantRows({ name: 'demo', count: 2, missing: undefined, empty: null })).toEqual([
      { name: 'name', text: 'demo' },
      { name: 'count', text: '2' },
      { name: 'missing', text: 'undefined' },
      { name: 'empty', text: 'null' },
    ]);
  });

  it('shows a config once and names it at its other names', () => {
    const rows = constantRows({
      expoConfig: { slug: 'demo-app' },
      manifest: { slug: 'demo-app' },
      easConfig: { projectId: 'other' },
      expoGoConfig: { slug: 'demo-app' },
    });

    expect(rows.map((row) => row.text)).toEqual([
      '{\n  "slug": "demo-app"\n}',
      'Same value as expoConfig',
      '{\n  "projectId": "other"\n}',
      'Same value as expoConfig',
    ]);
  });

  it('repeats equal values that are not objects', () => {
    const rows = constantRows({ a: null, b: null, c: 'bare', d: 'bare' });

    expect(rows.map((row) => row.text)).toEqual(['null', 'null', 'bare', 'bare']);
  });

  it('skips functions', () => {
    expect(constantRows({ read: () => 1, platform: 'ios' })).toEqual([
      { name: 'platform', text: 'ios' },
    ]);
  });
});
