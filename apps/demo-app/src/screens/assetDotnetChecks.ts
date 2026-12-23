import { downloadAsync } from 'expo-asset-dotnet';

import { expectError, expectMatch } from '../checks/expect';
import type { Check } from '../checks/gallery';
import { localFileUri, sampleAsset } from './assetUpstreamChecks';

export const assetDotnetChecks: Check[] = [
  {
    id: 'download',
    title: 'downloadAsync() returns a local file URI',
    run: async () => {
      const { uri, hash, type } = sampleAsset();
      expectMatch(await downloadAsync(uri, hash, type), localFileUri);
    },
  },
  {
    id: 'invalid-type',
    title: 'downloadAsync() rejects an invalid type',
    run: async () => {
      const { uri, hash } = sampleAsset();
      const error = await expectError(() => downloadAsync(uri, hash, '!'));
      expectMatch((error as Error).message, /Asset type must match/);
    },
  },
];
