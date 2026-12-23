import type { Screen } from '../checks/gallery';
import { assetDotnetChecks } from './assetDotnetChecks';
import { assetUpstreamChecks } from './assetUpstreamChecks';

export const assetScreen: Screen = {
  id: 'asset',
  title: 'Asset',
  sections: [
    {
      id: 'asset-upstream',
      title: 'expo-asset',
      source: 'upstream Expo',
      checks: assetUpstreamChecks,
    },
    {
      id: 'asset-dotnet',
      title: 'expo-asset-dotnet',
      source: '.NET',
      checks: assetDotnetChecks,
    },
  ],
};
