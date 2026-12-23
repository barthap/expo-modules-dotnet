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
      // On Android release builds, fromModule() can mark its asset as already downloaded.
      // A new asset makes every run download.
      const asset = new Asset({ name, type, hash, uri, width, height });
      await asset.downloadAsync();
      expectMatch(asset.localUri as string, localFileUri);
    },
  },
];
