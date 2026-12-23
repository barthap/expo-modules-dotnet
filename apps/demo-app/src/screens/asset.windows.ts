import { Asset } from 'expo-asset';

import { expectError, expectMatch } from '../checks/expect';
import type { Screen } from '../checks/gallery';
import { assetUpstreamChecks } from './assetUpstreamChecks';

export const assetScreen: Screen = {
  id: 'asset',
  title: 'Asset',
  sections: [
    {
      id: 'asset-dotnet',
      title: 'Upstream API, answered by .NET',
      source: '.NET',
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
  ],
};
