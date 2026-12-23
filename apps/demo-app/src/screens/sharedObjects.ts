import {
  addCounterChangeListener,
  createCounter,
  echoCounter,
  makeCounter,
  type ExampleCounter,
} from 'example-module';

import { expectEqual, expectError, expectMatch } from '../checks/expect';
import type { Screen } from '../checks/gallery';

async function withCounter(
  counter: ExampleCounter,
  use: (counter: ExampleCounter) => void | Promise<void>
) {
  try {
    await use(counter);
  } finally {
    counter.release();
  }
}

export const sharedObjectsScreen: Screen = {
  id: 'shared-objects',
  title: 'Shared objects',
  sections: [
    {
      id: 'shared-objects',
      title: 'Shared objects',
      source: '.NET',
      checks: [
        {
          id: 'state',
          title: 'A counter keeps its state',
          run: () =>
            withCounter(createCounter(40), (counter) => {
              expectEqual(counter.increment(2), 42);
              expectEqual(counter.count, 42);
            }),
        },
        {
          id: 'from-csharp',
          title: 'C# creates a counter',
          run: () => withCounter(makeCounter(5), (counter) => expectEqual(counter.count, 5)),
        },
        {
          id: 'identity',
          title: 'A counter keeps its identity after a round trip',
          run: () =>
            withCounter(createCounter(0), (counter) =>
              expectEqual(echoCounter(counter) === counter, true)
            ),
        },
        {
          id: 'change-event',
          title: 'The change event arrives',
          run: () =>
            withCounter(createCounter(1), async (counter) => {
              const values: number[] = [];
              const subscription = addCounterChangeListener(counter, (value) => values.push(value));
              try {
                await counter.incrementAndEmitAsync(3);
                expectEqual(values, [4]);
              } finally {
                subscription.remove();
              }
            }),
        },
        {
          id: 'released',
          title: 'A released counter throws',
          run: async () => {
            const counter = createCounter(0);
            counter.release();
            const error = await expectError(() => counter.increment(1));
            expectMatch((error as Error).message, /not an active shared object/);
          },
        },
      ],
    },
  ],
};
