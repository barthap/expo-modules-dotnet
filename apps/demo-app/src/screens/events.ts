import { addStatusListener, emitStatusAsync } from 'example-module';

import { expectEqual } from '../checks/expect';
import type { Screen } from '../checks/gallery';

export const eventsScreen: Screen = {
  id: 'events',
  title: 'Events',
  sections: [
    {
      id: 'events',
      title: 'Events',
      source: '.NET',
      checks: [
        {
          id: 'arrives',
          title: 'The status event arrives',
          run: async () => {
            const payloads: string[] = [];
            const subscription = addStatusListener((payload) => payloads.push(payload));
            try {
              await emitStatusAsync('gallery');
              expectEqual(payloads, ['C# event: gallery']);
            } finally {
              subscription.remove();
            }
          },
        },
        {
          id: 'removed',
          title: 'A removed listener gets nothing',
          run: async () => {
            const removedPayloads: string[] = [];
            const keptPayloads: string[] = [];
            const removed = addStatusListener((payload) => removedPayloads.push(payload));
            try {
              const kept = addStatusListener((payload) => keptPayloads.push(payload));
              try {
                removed.remove();
                await emitStatusAsync('gallery');
                expectEqual(removedPayloads, []);
                expectEqual(keptPayloads.length, 1);
              } finally {
                kept.remove();
              }
            } finally {
              removed.remove();
            }
          },
        },
      ],
    },
  ],
};
