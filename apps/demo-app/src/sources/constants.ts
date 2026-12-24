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
];
