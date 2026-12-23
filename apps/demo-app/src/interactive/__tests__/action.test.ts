import { describe, expect, it } from 'vitest';

import { runAction } from '../action';

describe('runAction', () => {
  it('gives the returned value', async () => {
    await expect(runAction(() => 42)).resolves.toEqual({ status: 'done', value: 42 });
    await expect(runAction(async () => 'later')).resolves.toEqual({
      status: 'done',
      value: 'later',
    });
  });

  it('gives the error of a sync throw', async () => {
    await expect(
      runAction(() => {
        throw new Error('Broken');
      })
    ).resolves.toEqual({ status: 'failed', error: 'Broken' });
  });

  it('gives the error of a rejection', async () => {
    const error = Object.assign(new Error('Broken'), { code: 'ERR_BROKEN' });
    await expect(runAction(() => Promise.reject(error))).resolves.toEqual({
      status: 'failed',
      error: 'Broken (ERR_BROKEN)',
    });
  });
});
