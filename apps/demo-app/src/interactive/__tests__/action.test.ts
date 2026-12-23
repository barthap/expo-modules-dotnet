import { describe, expect, it, vi } from 'vitest';

import { createAction, runAction, type ActionState } from '../action';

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

describe('createAction', () => {
  // Two calls. The newer one ends first, and then the older one ends with `endOlder`.
  async function statesOfTwoCalls(endOlder: (call: PromiseWithResolvers<string>) => void) {
    const states: ActionState<string>[] = [];
    const run = createAction<string>((state) => states.push(state));
    const older = Promise.withResolvers<string>();
    const newer = Promise.withResolvers<string>();
    run(() => older.promise);
    run(() => newer.promise);
    newer.resolve('newer');
    await vi.waitFor(() => expect(states).toContainEqual({ status: 'done', value: 'newer' }));
    endOlder(older);
    // Lets every callback of the older call run.
    await new Promise((resolve) => setTimeout(resolve));
    return states;
  }

  const onlyNewer = [
    { status: 'running' },
    { status: 'running' },
    { status: 'done', value: 'newer' },
  ];

  it('drops the value of an older call that ends last', async () => {
    const states = await statesOfTwoCalls((older) => older.resolve('older'));
    expect(states).toEqual(onlyNewer);
  });

  it('drops the error of an older call that ends last', async () => {
    const states = await statesOfTwoCalls((older) => older.reject(new Error('Older')));
    expect(states).toEqual(onlyNewer);
  });
});
