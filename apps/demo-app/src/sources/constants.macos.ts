import dotnetConstants from 'expo-constants-dotnet';

import { constantsDotnetChecks } from '../screens/constantsDotnetChecks';
import { constantsUpstreamChecks } from '../screens/constantsUpstreamChecks';
import type { ApiSource, ConstantsApi } from './apiSource';
import { upstreamConstantsApi } from './upstream';

export const constantsSources: ApiSource<ConstantsApi>[] = [
  {
    id: 'upstream',
    title: 'expo-constants',
    source: 'upstream Expo',
    api: upstreamConstantsApi,
    checks: constantsUpstreamChecks,
  },
  {
    id: 'dotnet',
    title: 'expo-constants-dotnet',
    source: '.NET',
    api: {
      read: () => ({
        ...dotnetConstants,
        manifest: JSON.parse(dotnetConstants.manifest ?? 'null'),
      }),
    },
    checks: constantsDotnetChecks,
  },
];
