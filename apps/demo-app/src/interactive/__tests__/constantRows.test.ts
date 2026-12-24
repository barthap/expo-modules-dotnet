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

  it('shows an object once and names it at its other names', () => {
    const config = { slug: 'demo-app' };
    const rows = constantRows({
      expoConfig: config,
      manifest: config,
      easConfig: { projectId: 'other' },
      expoGoConfig: config,
    });

    expect(rows.map((row) => row.text)).toEqual([
      '{\n  "slug": "demo-app"\n}',
      'Same value as expoConfig',
      '{\n  "projectId": "other"\n}',
      'Same value as expoConfig',
    ]);
  });

  // Two empty objects have the same JSON text, but they are not one value.
  it('does not call two objects with equal contents the same', () => {
    const rows = constantRows({ a: {}, b: {} });

    expect(rows.map((row) => row.text)).toEqual(['{}', '{}']);
  });

  // A long object, such as the font list of iOS, would push the simple values far down.
  it('shows the simple values before the objects, each group in its order', () => {
    const rows = constantRows({ fonts: ['A'], name: 'demo', config: {}, empty: null });

    expect(rows.map((row) => row.name)).toEqual(['name', 'empty', 'fonts', 'config']);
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
