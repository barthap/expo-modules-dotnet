import { divide, divideAsync } from 'example-module';

import { expectEqual, expectError, expectThrow } from '../checks/expect';
import type { Screen } from '../checks/gallery';

function expectDivisionByZero(error: unknown) {
  const { code, message } = error as Error & { code?: string };
  expectEqual(code, 'ERR_DIVISION_BY_ZERO');
  expectEqual(message, 'Cannot divide by zero.');
}

export const errorsScreen: Screen = {
  id: 'errors',
  title: 'Errors',
  sections: [
    {
      id: 'errors',
      title: 'Errors',
      source: '.NET',
      checks: [
        {
          id: 'sync',
          title: 'divide() throws a coded error',
          run: () => expectDivisionByZero(expectThrow(() => divide(1, 0))),
        },
        {
          id: 'async',
          title: 'divideAsync() rejects with a coded error',
          run: async () => {
            // Called outside expectError, so that a sync throw fails the check.
            const result = divideAsync(1, 0);
            expectDivisionByZero(await expectError(() => result));
          },
        },
      ],
    },
  ],
};
