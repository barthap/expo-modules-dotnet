import { downloadAsync } from 'expo-asset-dotnet';

import { assetDotnetChecks } from '../screens/assetDotnetChecks';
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
  {
    id: 'dotnet',
    title: 'expo-asset-dotnet',
    source: '.NET',
    api: { download: (uri, type) => downloadAsync(uri, null, type) },
    checks: assetDotnetChecks,
  },
];
