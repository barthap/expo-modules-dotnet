import type { Screen } from '../checks/gallery';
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
  ],
};
