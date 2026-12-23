import type { Screen } from '../checks/gallery';
import { constantsDotnetChecks } from './constantsDotnetChecks';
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
    {
      id: 'constants-dotnet',
      title: 'expo-constants-dotnet',
      source: '.NET',
      checks: constantsDotnetChecks,
    },
  ],
};
