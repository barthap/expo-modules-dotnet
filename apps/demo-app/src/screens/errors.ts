import { divide, divideAsync } from 'example-module';

import { expectEqual, expectError } from '../checks/expect';
import type { Screen } from '../checks/gallery';

async function expectDivisionByZero(action: () => unknown) {
  const { code, message } = (await expectError(action)) as Error & { code?: string };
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
          run: () => expectDivisionByZero(() => divide(1, 0)),
        },
        {
          id: 'async',
          title: 'divideAsync() rejects with a coded error',
          run: () => expectDivisionByZero(() => divideAsync(1, 0)),
        },
      ],
    },
  ],
};
