import { describeUser } from 'example-module';

import { expectEqual } from '../checks/expect';
import type { Screen } from '../checks/gallery';

export const recordsScreen: Screen = {
  id: 'records',
  title: 'Records',
  sections: [
    {
      id: 'records',
      title: 'Records',
      source: '.NET',
      checks: [
        {
          id: 'round-trip',
          title: 'describeUser() returns the record with a summary',
          run: () =>
            expectEqual(describeUser({ name: 'Ada', age: 37 }), {
              name: 'Ada',
              age: 37,
              summary: 'Ada is 37',
            }),
        },
        {
          id: 'new-object',
          title: 'The result is not the input object',
          run: () => {
            const input = { name: 'Ada', age: 37 };
            const result = describeUser(input);
            expectEqual(result.name, 'Ada');
            expectEqual(result === input, false);
          },
        },
      ],
    },
  ],
};
