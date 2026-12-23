import { Asset } from 'expo-asset';

import { expectError, expectMatch } from '../checks/expect';
import { assetUpstreamChecks } from '../screens/assetUpstreamChecks';
import type { ApiSource, AssetApi } from './apiSource';
import { upstreamAssetApi } from './upstream';

export const assetSources: ApiSource<AssetApi>[] = [
  {
    id: 'dotnet',
    title: 'Upstream API',
    source: '.NET',
    api: upstreamAssetApi,
    checks: [
      ...assetUpstreamChecks,
      {
        id: 'source',
        title: 'The upstream import reaches .NET',
        run: async () => {
          const asset = new Asset({ name: 'source', type: '!', uri: 'file:///demo-app/source' });
          // Only the .NET module rejects this. The expo-desktop stub returns a file: URI
          // unchanged.
          // @ref docs/specs/demo-app.md "Demo Sections Name Their Source"
          const error = await expectError(() => asset.downloadAsync());
          expectMatch((error as Error).message, /Asset type must match/);
        },
      },
    ],
  },
];
