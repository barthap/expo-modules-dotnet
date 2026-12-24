import { describe, expect, it } from 'vitest';

import { sectionsOf, type ApiSource } from '../apiSource';

const upstream: ApiSource<null> = {
  id: 'upstream',
  title: 'expo-crypto',
  source: 'upstream Expo',
  api: null,
  checks: [{ id: 'sha256', title: 'SHA-256', run: () => {} }],
};
const dotnet: ApiSource<null> = {
  id: 'dotnet',
  title: 'expo-crypto-dotnet',
  source: '.NET',
  api: null,
  checks: [{ id: 'sha512', title: 'SHA-512', run: () => {} }],
};

describe('sectionsOf', () => {
  // Tools find a check by its test ID, which holds the section ID.
  it('keeps the section IDs of the checks', () => {
    expect(
      sectionsOf('crypto', [upstream, dotnet]).map(({ id, title, source }) => [id, title, source])
    ).toEqual([
      ['crypto-upstream', 'expo-crypto', 'upstream Expo'],
      ['crypto-dotnet', 'expo-crypto-dotnet', '.NET'],
    ]);
  });

  it('passes the checks through unchanged', () => {
    const [first, second] = sectionsOf('crypto', [upstream, dotnet]);

    expect(first.checks).toBe(upstream.checks);
    expect(second.checks).toBe(dotnet.checks);
  });
});
