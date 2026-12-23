import type { Screen } from '../checks/gallery';
import { constantsUpstreamChecks } from './constantsUpstreamChecks';

export const constantsScreen: Screen = {
  id: 'constants',
  title: 'Constants',
  sections: [
    {
      id: 'constants-upstream',
      title: 'expo-constants',
      source: 'upstream Expo',
      checks: constantsUpstreamChecks,
    },
  ],
};
