import { invertBytes, joinBytes } from 'example-module';

import { expectEqual } from '../checks/expect';
import type { Screen } from '../checks/gallery';

export const buffersScreen: Screen = {
  id: 'buffers',
  title: 'Buffers',
  sections: [
    {
      id: 'buffers',
      title: 'Buffers',
      source: '.NET',
      checks: [
        {
          id: 'in-place',
          title: 'C# inverts a Uint8Array in place',
          run: () => {
            const bytes = new Uint8Array([0, 1, 254, 255]);
            invertBytes(bytes);
            expectEqual(bytes, new Uint8Array([255, 254, 1, 0]));
          },
        },
        {
          id: 'view',
          title: 'Only the bytes of a subarray change',
          run: () => {
            const bytes = new Uint8Array([0, 1, 2, 3, 4]);
            invertBytes(bytes.subarray(1, 3));
            expectEqual(bytes, new Uint8Array([0, 254, 253, 3, 4]));
          },
        },
        {
          id: 'new-buffer',
          title: 'joinBytes() returns a new ArrayBuffer',
          run: () => {
            const joined = joinBytes(new Uint8Array([1]), new Uint8Array([2, 3]));
            expectEqual(joined instanceof ArrayBuffer, true);
            expectEqual(new Uint8Array(joined), new Uint8Array([1, 2, 3]));
          },
        },
      ],
    },
  ],
};
