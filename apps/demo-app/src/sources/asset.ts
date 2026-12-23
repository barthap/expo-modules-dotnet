import { assetUpstreamChecks } from '../screens/assetUpstreamChecks';
import type { ApiSource, AssetApi } from './apiSource';
import { upstreamAssetApi } from './upstream';

export const assetSources: ApiSource<AssetApi>[] = [
  {
    id: 'upstream',
    title: 'expo-asset',
    source: 'upstream Expo',
    api: upstreamAssetApi,
    checks: assetUpstreamChecks,
  },
];
