import Constants from 'expo-constants';
import dotnetConstants from 'expo-constants-dotnet';

import { expectEqual } from '../checks/expect';
import { constantsUpstreamChecks } from '../screens/constantsUpstreamChecks';
import type { ApiSource, ConstantsApi } from './apiSource';
import { upstreamConstantsApi } from './upstream';

export const constantsSources: ApiSource<ConstantsApi>[] = [
  {
    id: 'dotnet',
    title: 'Upstream API',
    source: '.NET',
    api: upstreamConstantsApi,
    checks: [
      ...constantsUpstreamChecks,
      {
        id: 'source',
        title: 'The upstream import reaches .NET',
        // The session ID is new in each module, so equal IDs mean one module.
        run: () => expectEqual(Constants.sessionId, dotnetConstants.sessionId),
      },
    ],
  },
];
