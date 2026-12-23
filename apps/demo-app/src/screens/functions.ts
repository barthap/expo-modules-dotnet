import { add, getMessageAsync, isReady } from 'example-module';

import { expectEqual } from '../checks/expect';
import type { Section } from '../checks/gallery';

export const functionsSection: Section = {
  id: 'functions',
  title: 'Functions',
  source: '.NET',
  checks: [
    {
      id: 'sync',
      title: 'add(22, 20) is 42',
      run: () => expectEqual(add(22, 20), 42),
    },
    {
      id: 'constant',
      title: 'isReady() is true',
      run: () => expectEqual(isReady(), true),
    },
    {
      id: 'async',
      title: 'getMessageAsync() returns the C# message',
      run: async () => expectEqual(await getMessageAsync(), 'Hello from async C#'),
    },
  ],
};
