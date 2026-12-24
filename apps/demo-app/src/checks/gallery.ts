export const CHECK_TIME_LIMIT_MS = 15_000;

export type CheckState =
  | { status: 'idle' | 'running' | 'passed' }
  | { status: 'failed'; error: string };

export type Check = { id: string; title: string; run: () => void | Promise<void> };

export type Section = {
  id: string;
  title: string;
  source: 'upstream Expo' | '.NET';
  checks: Check[];
};

export type Screen = { id: string; title: string; sections: Section[] };

export type Summary = { passed: number; failed: number; total: number };

export type GallerySnapshot = {
  running: boolean;
  states: Readonly<Record<string, CheckState>>; // key: checkTestId
};

export type Gallery = {
  getSnapshot(): GallerySnapshot; // same object until something changes
  subscribe(listener: () => void): () => void;
  run(sections: Section[]): Promise<void>;
  runAll(): Promise<void>;
};

export function checkTestId(sectionId: string, checkId: string): string {
  return `check-${sectionId}-${checkId}`;
}

// Each source of a screen once, for its row in a list.
export function sourcesOf(screen: Screen): Section['source'][] {
  return [...new Set(screen.sections.map((section) => section.source))];
}

export function summarize(sections: Section[], snapshot: GallerySnapshot): Summary {
  const statuses = testIds(sections).map((id) => snapshot.states[id]?.status);
  return {
    passed: statuses.filter((status) => status === 'passed').length,
    failed: statuses.filter((status) => status === 'failed').length,
    total: statuses.length,
  };
}

export function createGallery({
  screens,
  platform,
  log,
  timeLimitMs = CHECK_TIME_LIMIT_MS,
}: {
  screens: Screen[];
  platform: string;
  log: (line: string) => void;
  timeLimitMs?: number;
}): Gallery {
  const allSections = screens.flatMap((screen) => screen.sections);
  const states: Record<string, CheckState> = {};
  for (const id of testIds(allSections)) {
    if (id in states) {
      throw new Error(`Two checks have the test ID ${id}`);
    }
    states[id] = { status: 'idle' };
  }

  let snapshot: GallerySnapshot = { running: false, states };
  const listeners = new Set<() => void>();

  function update(running: boolean, changes: Record<string, CheckState> = {}) {
    snapshot = { running, states: { ...snapshot.states, ...changes } };
    listeners.forEach((listener) => listener());
  }

  // Resolves to the results of this run, or to nothing when another run is active.
  async function run(sections: Section[]): Promise<Summary | undefined> {
    if (snapshot.running) {
      return undefined;
    }
    try {
      update(
        true,
        Object.fromEntries(testIds(sections).map((id) => [id, { status: 'idle' as const }]))
      );
      for (const section of sections) {
        for (const check of section.checks) {
          const id = checkTestId(section.id, check.id);
          update(true, { [id]: { status: 'running' } });
          update(true, { [id]: await runCheck(check, timeLimitMs) });
        }
      }
      // Read the results now: a listener of the last update can start the next run.
      return summarize(sections, snapshot);
    } finally {
      update(false);
    }
  }

  return {
    getSnapshot: () => snapshot,
    subscribe(listener) {
      listeners.add(listener);
      return () => {
        listeners.delete(listener);
      };
    },
    async run(sections) {
      await run(sections);
    },
    async runAll() {
      const summary = await run(allSections);
      if (summary) {
        const { passed, failed, total } = summary;
        log(`[DemoApp] platform=${platform} passed=${passed} failed=${failed} total=${total}`);
      }
    },
  };
}

function testIds(sections: Section[]): string[] {
  return sections.flatMap((section) =>
    section.checks.map((check) => checkTestId(section.id, check.id))
  );
}

// @ref docs/specs/demo-app.md "Demo Checks Compare Results"
function runCheck(check: Check, timeLimitMs: number): Promise<CheckState> {
  return new Promise((resolve) => {
    const timedOut: CheckState = {
      status: 'failed',
      error: `no result after ${timeLimitMs / 1000} s`,
    };
    const start = Date.now();
    // Only the first call of resolve counts, so a late result changes nothing.
    const timer = setTimeout(() => resolve(timedOut), timeLimitMs);
    // The timer cannot fire while a check blocks the JS thread, so measure the time too.
    const settle = (state: CheckState) => {
      clearTimeout(timer);
      resolve(Date.now() - start >= timeLimitMs ? timedOut : state);
    };
    // The executor turns a sync throw into a rejection.
    new Promise<void>((done) => done(check.run())).then(
      () => settle({ status: 'passed' }),
      (error) => settle({ status: 'failed', error: errorText(error) })
    );
  });
}

export function errorText(error: unknown): string {
  if (error instanceof Error) {
    return error.message;
  }
  try {
    return String(error);
  } catch {
    // An object without a prototype cannot become a string.
    return Object.prototype.toString.call(error);
  }
}
