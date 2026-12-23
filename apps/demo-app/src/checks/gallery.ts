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

  async function run(sections: Section[]): Promise<boolean> {
    if (snapshot.running) {
      return false;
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
    } finally {
      update(false);
    }
    return true;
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
      if (await run(allSections)) {
        const { passed, failed, total } = summarize(allSections, snapshot);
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

function runCheck(check: Check, timeLimitMs: number): Promise<CheckState> {
  return new Promise((resolve) => {
    // Only the first call of resolve counts, so a late result changes nothing.
    const fail = (error: unknown) => resolve({ status: 'failed', error: errorText(error) });
    const timer = setTimeout(
      () => fail(new Error(`no result after ${timeLimitMs / 1000} s`)),
      timeLimitMs
    );
    // The executor turns a sync throw into a rejection.
    new Promise<void>((done) => done(check.run())).then(
      () => {
        clearTimeout(timer);
        resolve({ status: 'passed' });
      },
      (error) => {
        clearTimeout(timer);
        fail(error);
      }
    );
  });
}

function errorText(error: unknown): string {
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
