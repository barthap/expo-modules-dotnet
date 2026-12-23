// Every platform can import these packages. On Windows, Metro sends the imports to .NET.
import { Asset } from 'expo-asset';
import Constants from 'expo-constants';

import type { AssetApi, ConstantsApi } from './apiSource';

export const upstreamAssetApi: AssetApi = {
  download: async (uri, type) => {
    const asset = new Asset({ name: 'download', type, uri, hash: null });
    await asset.downloadAsync();
    return asset.localUri as string;
  },
};

export const upstreamConstantsApi: ConstantsApi = {
  read: () => ({ ...Constants }),
};
