import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

import { checkTestId, createGallery, sourcesOf, summarize } from '../gallery';
import type { Check, Screen, Section } from '../gallery';

function check(id: string, run: Check['run'] = () => {}): Check {
  return { id, title: id, run };
}

function section(id: string, checks: Check[]): Section {
  return { id, title: id, source: '.NET', checks };
}

function setup(checks: Check[], timeLimitMs?: number) {
  const sections = [section('s', checks)];
  const screens: Screen[] = [{ id: 'screen', title: 'Screen', sections }];
  const log = vi.fn<(line: string) => void>();
  const gallery = createGallery({ screens, platform: 'macos', log, timeLimitMs });
  const state = (id: string) => gallery.getSnapshot().states[checkTestId('s', id)];
  return { gallery, sections, log, state };
}

describe('sourcesOf', () => {
  it('names each source of a screen once, in the order of the sections', () => {
    const sections: Section[] = [
      { ...section('a', []), source: 'upstream Expo' },
      section('b', []),
      section('c', []),
    ];

    expect(sourcesOf({ id: 'screen', title: 'Screen', sections })).toEqual([
      'upstream Expo',
      '.NET',
    ]);
  });
});

function deferred() {
  let resolve!: () => void;
  let reject!: (error: unknown) => void;
  const promise = new Promise<void>((res, rej) => {
    resolve = res;
    reject = rej;
  });
  return { promise, resolve, reject };
}

const fail = (value: unknown) => () => {
  throw value;
};

beforeEach(() => {
  vi.useFakeTimers();
});

afterEach(() => {
  vi.useRealTimers();
});

it('builds the test ID from the section and the check', () => {
  expect(checkTestId('math', 'add')).toBe('check-math-add');
});

describe('results', () => {
  it('records a pass and each kind of thrown value', async () => {
    const { gallery, sections, state } = setup([
      check('ok'),
      check('error', fail(new Error('broken'))),
      check('text', fail('text')),
      check('nothing', fail(undefined)),
      check('bare', fail(Object.create(null))),
      check('rejected', () => Promise.reject(new Error('later'))),
    ]);
    await gallery.run(sections);

    expect(state('ok')).toEqual({ status: 'passed' });
    expect(state('error')).toEqual({ status: 'failed', error: 'broken' });
    expect(state('text')).toEqual({ status: 'failed', error: 'text' });
    expect(state('nothing')).toEqual({ status: 'failed', error: 'undefined' });
    expect(state('bare')).toEqual({ status: 'failed', error: '[object Object]' });
    expect(state('rejected')).toEqual({ status: 'failed', error: 'later' });
    expect(summarize(sections, gallery.getSnapshot())).toEqual({ passed: 1, failed: 5, total: 6 });
  });

  it('starts the second check only after the first settles', async () => {
    const first = deferred();
    const second = vi.fn();
    const { gallery, sections, state } = setup([
      check('first', () => first.promise),
      check('second', second),
    ]);
    const done = gallery.run(sections);
    await vi.advanceTimersByTimeAsync(100);

    expect(state('first')).toEqual({ status: 'running' });
    expect(state('second')).toEqual({ status: 'idle' });
    expect(second).not.toHaveBeenCalled();
    expect(gallery.getSnapshot().running).toBe(true);

    first.resolve();
    await done;
    expect(second).toHaveBeenCalledTimes(1);
    expect(gallery.getSnapshot().running).toBe(false);
  });

  it('clears the time limit of a check that settles', async () => {
    const { gallery, sections } = setup([check('ok'), check('bad', fail(new Error('x')))]);
    await gallery.run(sections);

    expect(vi.getTimerCount()).toBe(0);
  });
});

describe('time limit', () => {
  it('fails a check without a result after 15 s and runs the next one', async () => {
    const { gallery, sections, state } = setup([
      check('stuck', () => new Promise<void>(() => {})),
      check('next'),
    ]);
    const done = gallery.run(sections);

    await vi.advanceTimersByTimeAsync(14_999);
    expect(state('stuck')).toEqual({ status: 'running' });

    await vi.advanceTimersByTimeAsync(1);
    await done;
    expect(state('stuck')).toEqual({ status: 'failed', error: 'no result after 15 s' });
    expect(state('next')).toEqual({ status: 'passed' });
  });

  it('uses the given limit in the error text', async () => {
    const { gallery, sections, state } = setup(
      [check('stuck', () => new Promise<void>(() => {}))],
      2_000
    );
    const done = gallery.run(sections);
    await vi.advanceTimersByTimeAsync(2_000);
    await done;

    expect(state('stuck')).toEqual({ status: 'failed', error: 'no result after 2 s' });
  });

  // While a check blocks the JS thread, the timer cannot fire. setSystemTime moves the clock
  // and runs no timer, as a blocking call does.
  const block = () => {
    vi.setSystemTime(Date.now() + 15_000);
  };

  it.each<[string, Check['run']]>([
    ['synchronous', block],
    ['asynchronous', async () => block()],
    [
      'throwing',
      () => {
        block();
        throw new Error('broken');
      },
    ],
  ])('fails a %s check that blocks past its limit', async (_, run) => {
    const { gallery, sections, state } = setup([check('blocking', run), check('next')]);
    await gallery.run(sections);

    expect(state('blocking')).toEqual({ status: 'failed', error: 'no result after 15 s' });
    expect(state('next')).toEqual({ status: 'passed' });
  });

  it.each(['resolve', 'reject'] as const)('ignores a late %s', async (outcome) => {
    const unhandled = vi.fn();
    process.on('unhandledRejection', unhandled);
    try {
      const late = deferred();
      const { gallery, sections, state } = setup([check('slow', () => late.promise)]);
      const done = gallery.run(sections);
      await vi.advanceTimersByTimeAsync(15_000);
      await done;
      const snapshot = gallery.getSnapshot();

      late[outcome](new Error('late'));
      // Node reports an unhandled rejection only after a real turn of the event loop.
      vi.useRealTimers();
      await new Promise((resolve) => setTimeout(resolve, 0));

      expect(gallery.getSnapshot()).toBe(snapshot);
      expect(state('slow')).toEqual({ status: 'failed', error: 'no result after 15 s' });
      expect(unhandled).not.toHaveBeenCalled();
    } finally {
      process.off('unhandledRejection', unhandled);
    }
  });
});

describe('runs', () => {
  it('calls no check a second time while a run is active', async () => {
    const pending = deferred();
    const run = vi.fn(() => pending.promise);
    const { gallery, sections, log } = setup([check('only', run)]);
    const done = gallery.run(sections);

    await gallery.run(sections);
    await gallery.runAll();
    pending.resolve();
    await done;

    expect(run).toHaveBeenCalledTimes(1);
    expect(log).not.toHaveBeenCalled();
  });

  it('resets the states to idle and calls each check again', async () => {
    const first = vi.fn();
    const second = vi.fn();
    const { gallery, state } = setup([check('first', first), check('second', second)]);
    await gallery.runAll();

    const seen: string[] = [];
    gallery.subscribe(() => seen.push(`${state('first').status} ${state('second').status}`));
    await gallery.runAll();

    expect(seen[0]).toBe('idle idle');
    expect(first).toHaveBeenCalledTimes(2);
    expect(second).toHaveBeenCalledTimes(2);
  });

  it('runs only the given sections and keeps the other results', async () => {
    const a = vi.fn();
    const b = vi.fn();
    const sections = [section('a', [check('x', a)]), section('b', [check('x', b)])];
    const screens = sections.map((s) => ({ id: s.id, title: s.id, sections: [s] }));
    const gallery = createGallery({ screens, platform: 'ios', log: () => {} });
    await gallery.run([sections[0]]);
    await gallery.run([sections[1]]);

    expect(a).toHaveBeenCalledTimes(1);
    expect(b).toHaveBeenCalledTimes(1);
    expect(gallery.getSnapshot().states).toEqual({
      'check-a-x': { status: 'passed' },
      'check-b-x': { status: 'passed' },
    });
  });

  it('logs one summary line for runAll and none for run', async () => {
    const { gallery, sections, log } = setup([check('ok'), check('bad', fail(new Error('x')))]);
    await gallery.run(sections);
    expect(log).not.toHaveBeenCalled();

    await gallery.runAll();
    expect(log.mock.calls).toEqual([['[DemoApp] platform=macos passed=1 failed=1 total=2']]);
  });

  it('logs the results of its run when a listener starts the next one', async () => {
    const { gallery, log } = setup([check('ok'), check('bad', fail(new Error('x')))]);
    let next: Promise<void> | undefined;
    gallery.subscribe(() => {
      if (!gallery.getSnapshot().running) {
        next ??= gallery.runAll();
      }
    });
    await gallery.runAll();
    await next;

    const line = '[DemoApp] platform=macos passed=1 failed=1 total=2';
    expect(log.mock.calls).toEqual([[line], [line]]);
  });

  it('can run again after a subscriber throws', async () => {
    const run = vi.fn();
    const { gallery, sections, state } = setup([check('ok', run)]);
    const unsubscribe = gallery.subscribe(() => {
      unsubscribe();
      throw new Error('subscriber');
    });

    await expect(gallery.run(sections)).rejects.toThrow('subscriber');
    expect(gallery.getSnapshot().running).toBe(false);

    await gallery.run(sections);
    expect(run).toHaveBeenCalledTimes(1);
    expect(state('ok')).toEqual({ status: 'passed' });
  });
});

describe('store', () => {
  it('calls no check before a run', () => {
    const run = vi.fn();
    const { gallery } = setup([check('a', run), check('b', run)]);

    expect(run).not.toHaveBeenCalled();
    expect(gallery.getSnapshot()).toEqual({
      running: false,
      states: { 'check-s-a': { status: 'idle' }, 'check-s-b': { status: 'idle' } },
    });
  });

  it('returns the same snapshot until something changes', async () => {
    const { gallery, sections } = setup([check('ok')]);
    const before = gallery.getSnapshot();
    expect(gallery.getSnapshot()).toBe(before);

    const listener = vi.fn();
    const unsubscribe = gallery.subscribe(listener);
    await gallery.run(sections);
    expect(listener).toHaveBeenCalled();
    expect(gallery.getSnapshot()).not.toBe(before);
    expect(before.states['check-s-ok']).toEqual({ status: 'idle' });

    unsubscribe();
    listener.mockClear();
    await gallery.run(sections);
    expect(listener).not.toHaveBeenCalled();
  });

  it('rejects two checks with the same test ID, also across screens', () => {
    const screens = ['one', 'two'].map((id) => ({
      id,
      title: id,
      sections: [section('s', [check('a')])],
    }));

    expect(() => createGallery({ screens, platform: 'ios', log: () => {} })).toThrow(/check-s-a/);
  });
});
