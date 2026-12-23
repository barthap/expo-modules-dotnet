import { Asset } from 'expo-asset';

import { expectMatch } from '../checks/expect';
import type { Check } from '../checks/gallery';

export const localFileUri = /^file:\/\/.+/;

// Matches no file. With the real MD5, a native module returns the cached file and downloads nothing.
export const unmatchedMd5 = '0'.repeat(32);

export function sampleAsset(): Asset {
  return Asset.fromModule(require('../../assets/sample.png'));
}

export const assetUpstreamChecks: Check[] = [
  {
    id: 'download',
    title: 'downloadAsync() returns a local file URI',
    run: async () => {
      const { name, type, uri, width, height } = sampleAsset();
      // On Android release builds, fromModule() can mark its asset as already downloaded, and
      // then the download makes no native call. A new asset avoids this.
      const asset = new Asset({ name, type, hash: unmatchedMd5, uri, width, height });
      await asset.downloadAsync();
      expectMatch(asset.localUri as string, localFileUri);
    },
  },
];
