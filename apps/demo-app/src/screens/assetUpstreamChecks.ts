import { Asset } from 'expo-asset';

import { expectMatch } from '../checks/expect';
import type { Check } from '../checks/gallery';

export const localFileUri = /^file:\/\/.+/;

export function sampleAsset(): Asset {
  return Asset.fromModule(require('../../assets/sample.png'));
}

export const assetUpstreamChecks: Check[] = [
  {
    id: 'download',
    title: 'downloadAsync() returns a local file URI',
    run: async () => {
      const { name, type, hash, uri, width, height } = sampleAsset();
      // fromModule() caches its asset, so a new one makes every run download again.
      const asset = new Asset({ name, type, hash, uri, width, height });
      await asset.downloadAsync();
      expectMatch(asset.localUri as string, localFileUri);
    },
  },
];
