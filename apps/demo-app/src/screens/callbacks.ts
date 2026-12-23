import { transformWithCallback } from 'example-module';

import { expectEqual } from '../checks/expect';
import type { Screen } from '../checks/gallery';

export const callbacksScreen: Screen = {
  id: 'callbacks',
  title: 'Callbacks',
  sections: [
    {
      id: 'callbacks',
      title: 'Callbacks',
      source: '.NET',
      checks: [
        {
          id: 'result',
          title: 'C# returns the result of the callback',
          run: () =>
            expectEqual(
              transformWithCallback('JS', (value) => value + '!'),
              'C# sent JS!'
            ),
        },
        {
          id: 'argument',
          title: 'The callback runs once with the value from C#',
          run: () => {
            const received: string[] = [];
            transformWithCallback('JS', (value) => {
              received.push(value);
              return value;
            });
            expectEqual(received, ['C# sent JS']);
          },
        },
      ],
    },
  ],
};
